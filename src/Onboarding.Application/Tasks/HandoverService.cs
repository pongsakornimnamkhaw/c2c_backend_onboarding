using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auditing;
using Onboarding.Application.Auth;
using Onboarding.Application.Common;
using Onboarding.Application.Notifications;
using Onboarding.Application.Security;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Tasks;

/// <summary>
/// การทำงานในแต่ละงาน นัดรับอุปกรณ์ รายงานตัว ยืนยันรับ และแจ้งปัญหา
/// กติกาเปลี่ยนสถานะอยู่ที่ PlanTask — service นี้ตรวจสิทธิ์ ความเป็นเจ้าของ บันทึก Handover และประวัติ
/// </summary>
public sealed class HandoverService(
    IOnboardingDbContext db,
    ICurrentUser user,
    NewHireIdentity identity,
    ScopeAuthorizer auth,
    TaskAccess access,
    AuditTrail audit,
    NotificationService notifications,
    TimeProvider time)
{
    /// <summary>ฝ่ายที่เปิดบัญชีให้พนักงานใหม่ จึงกรอกอีเมลบริษัทได้</summary>
    private const string AccountTeamCode = "IT";

    public async Task<PlanTask> StartAsync(int taskId, CancellationToken ct = default)
    {
        var task = await LoadForAssigneeAsync(taskId, ct);
        task.Start();
        Record("task_started", task);
        await db.SaveChangesAsync(ct);
        return task;
    }

    public async Task<PlanTask> CompleteAsync(int taskId, string? companyEmail, CancellationToken ct = default)
    {
        var task = await LoadForAssigneeAsync(taskId, ct);

        if (task.RequiresUpload && !task.Documents.Any(d => d.Status == DocumentStatus.Approved))
            throw new ConflictException("งานอัปโหลดเอกสารจบได้เมื่อ HR อนุมัติเอกสารแล้ว");

        if (!string.IsNullOrWhiteSpace(companyEmail))
            await SetCompanyEmailAsync(task, companyEmail, ct);

        task.Complete(user.ActorEmail, time.GetUtcNow());
        Record("task_completed", task);
        await PlanClosure.TryCloseAsync(db, task.Plan, ct: ct);
        await db.SaveChangesAsync(ct);
        return task;
    }

    public async Task<PlanTask> SkipAsync(int taskId, string? reason, CancellationToken ct = default)
    {
        var task = await access.LoadAsync(taskId, ct);
        TaskAccess.RequireOpenPlan(task.Plan);
        if (!await access.IsAssigneeAsync(task, ct))
            await auth.RequireHrScopeAsync(task.Plan.ScopeId, ct);

        task.Skip();
        Record("task_skipped", task, reason);
        await PlanClosure.TryCloseAsync(db, task.Plan, ct: ct);
        await db.SaveChangesAsync(ct);
        return task;
    }

    /// <summary>ผู้รับผิดชอบแจ้งว่างานติด — ระบุฝ่ายที่รอด้วยรหัสฝ่ายหรือ id ก็ได้ (ไม่บังคับ)</summary>
    public async Task<PlanTask> BlockAsync(
        int taskId, string? reason, int? waitingOnTeamId, string? waitingOnTeamCode, CancellationToken ct = default)
    {
        var task = await LoadForAssigneeAsync(taskId, ct);
        if (string.IsNullOrWhiteSpace(reason)) throw Invalid.Field("reason", "กรุณาระบุว่างานติดเพราะอะไร");

        Team? waitingOn = null;
        var code = waitingOnTeamCode?.Trim().ToUpperInvariant();
        if (waitingOnTeamId is not null || !string.IsNullOrEmpty(code))
        {
            waitingOn = await db.Teams.FirstOrDefaultAsync(t => waitingOnTeamId != null ? t.Id == waitingOnTeamId : t.Code == code, ct)
                ?? throw Invalid.Field(waitingOnTeamId is not null ? "waitingOnTeamId" : "waitingOnTeamCode", "ไม่พบฝ่ายที่ระบุ");
        }

        task.Block(reason, waitingOn, time.GetUtcNow());
        Record("task_blocked", task, task.BlockedReason);
        await db.SaveChangesAsync(ct);
        return task;
    }

    /// <summary>ปลดสถานะติด — งานที่ไม่ได้ติดอยู่คืนค่าเดิม ไม่เพิ่มประวัติ</summary>
    public async Task<PlanTask> UnblockAsync(int taskId, CancellationToken ct = default)
    {
        var task = await LoadForAssigneeAsync(taskId, ct);
        if (task.BlockedAt is null) return task;

        task.Unblock();
        Record("task_unblocked", task);
        await db.SaveChangesAsync(ct);
        return task;
    }

    public async Task<PlanTask> ReadyForPickupAsync(int taskId, DateTimeOffset? appointmentAt, string? pickupLocation, CancellationToken ct = default)
    {
        var task = await LoadForAssigneeAsync(taskId, ct);

        if (appointmentAt is null) throw Invalid.Field("appointmentAt", "กรุณาระบุวันเวลานัดรับ");
        if (string.IsNullOrWhiteSpace(pickupLocation)) throw Invalid.Field("pickupLocation", "กรุณาระบุจุดรับของ");

        task.MarkReadyForPickup();
        task.Handover ??= new Handover { PlanTaskId = task.Id };
        task.Handover.AppointmentAt = appointmentAt.Value.ToUniversalTime();   // timestamptz รับเฉพาะ UTC
        task.Handover.PickupLocation = pickupLocation.Trim();
        task.Handover.PreparedBy = user.ActorEmail;
        task.Handover.ReadyAt = time.GetUtcNow();
        task.Handover.IssueNote = null;   // ประวัติปัญหาเดิมอยู่ใน audit_logs

        Record("handover_scheduled", task, $"นัดรับ {task.Handover.PickupLocation}");
        await db.SaveChangesAsync(ct);
        return task;
    }

    /// <summary>น้องใหม่รายงานตัวได้ตั้งแต่วันเริ่มงานตามเวลาไทย — กดซ้ำได้เวลาเดิม</summary>
    public async Task<DateTimeOffset> CheckInAsync(CancellationToken ct = default)
    {
        var hireId = await identity.RequireAsync(ct);
        var plan = await db.OnboardingPlans
            .Include(p => p.NewHire)
            .Where(p => p.NewHireId == hireId && p.Status != PlanStatus.Completed && p.Status != PlanStatus.Cancelled)
            .FirstOrDefaultAsync(ct)
            ?? throw new ConflictException("ไม่มีแผนที่กำลังดำเนินการสำหรับรายงานตัว");

        if (plan.CheckedInAt is null)
        {
            var startDate = plan.NewHire.StartDate;
            if (BangkokTime.Today(time) < startDate)
                throw new ConflictException(
                    $"ยังไม่ถึงวันเริ่มงาน รายงานตัวได้ตั้งแต่วันที่ {startDate.ToString("d MMM yyyy", CultureInfo.GetCultureInfo("th-TH"))}");

            plan.CheckedInAt = time.GetUtcNow();
            audit.Record("checked_in", "onboarding_plans", plan.Id);
            await db.SaveChangesAsync(ct);
        }
        return plan.CheckedInAt.Value;
    }

    /// <summary>ยืนยันรับได้เฉพาะเจ้าของแผนหลังรายงานตัว · กดซ้ำไม่สร้างรายการซ้ำ (T03, T04)</summary>
    public async Task<PlanTask> ReceiveAsync(int taskId, CancellationToken ct = default)
    {
        var task = await LoadForOwnerAsync(taskId, ct);
        if (task.Status == PlanTaskStatus.Received) return task;

        TaskAccess.RequireOpenPlan(task.Plan);
        RequireCheckedInAndScheduled(task);

        var now = time.GetUtcNow();
        task.Receive(user.ActorEmail, now);
        task.Handover!.ReceivedBy = user.ActorEmail;
        task.Handover.ReceivedAt = now;

        Record("handover_received", task);
        await PlanClosure.TryCloseAsync(db, task.Plan, ct: ct);
        await db.SaveChangesAsync(ct);
        return task;
    }

    public async Task<PlanTask> ReportIssueAsync(int taskId, string? reason, CancellationToken ct = default)
    {
        var task = await LoadForOwnerAsync(taskId, ct);
        if (string.IsNullOrWhiteSpace(reason)) throw Invalid.Field("reason", "กรุณาระบุปัญหาที่พบ");

        TaskAccess.RequireOpenPlan(task.Plan);
        RequireCheckedInAndScheduled(task);

        task.ReportIssue(reason);
        task.Handover!.IssueNote = reason.Trim();
        Record("issue_reported", task, reason.Trim());
        await notifications.QueueIssueAlertAsync(task, reason.Trim(), ct);
        await db.SaveChangesAsync(ct);
        return task;
    }

    private async Task<PlanTask> LoadForAssigneeAsync(int taskId, CancellationToken ct)
    {
        var task = await access.LoadAsync(taskId, ct);
        await access.RequireAssigneeAsync(task, ct);
        TaskAccess.RequireOpenPlan(task.Plan);
        return task;
    }

    /// <summary>เจ้าของแผนเท่านั้น: IT/HR กดแทนไม่ได้</summary>
    private async Task<PlanTask> LoadForOwnerAsync(int taskId, CancellationToken ct)
    {
        var task = await access.LoadAsync(taskId, ct);
        if (await identity.FindAsync(ct) != task.Plan.NewHireId) throw new ForbiddenException();
        return task;
    }

    private static void RequireCheckedInAndScheduled(PlanTask task)
    {
        if (task.Plan.CheckedInAt is null)
            throw new ConflictException("กรุณารายงานตัวก่อนยืนยันรับหรือแจ้งปัญหา");
        if (task.Status != PlanTaskStatus.ReadyForPickup || task.Handover is null)
            throw new ConflictException("ทีมยังไม่ได้ลงนัดรับของรายการนี้");
    }

    private async Task SetCompanyEmailAsync(PlanTask task, string companyEmail, CancellationToken ct)
    {
        if (task.AssigneeTeam?.Code != AccountTeamCode)
            throw new ForbiddenException("กรอกอีเมลบริษัทได้เฉพาะงานของฝ่าย IT");

        var email = companyEmail.Trim().ToLowerInvariant();
        if (!System.Net.Mail.MailAddress.TryCreate(email, out _))
            throw Invalid.Field("companyEmail", "รูปแบบอีเมลบริษัทไม่ถูกต้อง");
        if (await db.NewHires.AnyAsync(n => n.Id != task.Plan.NewHireId && n.CompanyEmail == email, ct))
            throw new ConflictException("อีเมลบริษัทนี้ถูกใช้แล้ว");

        task.Plan.NewHire.CompanyEmail = email;
    }

    private void Record(string action, PlanTask task, string? note = null)
        => audit.Record(action, "plan_tasks", task.Id, after: new { task.Status, Note = note });
}
