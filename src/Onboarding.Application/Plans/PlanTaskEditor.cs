using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auditing;
using Onboarding.Application.Common;
using Onboarding.Application.Security;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Plans;

public sealed record AddPlanTaskRequest(
    string TaskCode,
    string Title,
    string? Description,
    OnboardingStage Stage,
    string? Category,
    AssigneeType AssigneeType,
    int? AssigneeTeamId,
    string? AssigneeEmail,
    DateOnly DueDate,
    bool IsMandatory,
    bool IsBlocking,
    bool AllowManagerEdit,
    bool RequiresHandover,
    bool RequiresUpload,
    string? DocumentType);

public sealed record UpdatePlanTaskRequest(
    string? Title,
    string? Description,
    DateOnly? DueDate,
    AssigneeType? AssigneeType,
    int? AssigneeTeamId,
    string? AssigneeEmail,
    string Reason);

/// <summary>
/// เพิ่ม/แก้/ลบงานรายบุคคลในแผน (สเปกข้อ 10.4, 12 และ T05):
/// - หัวหน้า: เพิ่มงานเสริมได้ แก้/ลบได้เฉพาะลูกทีมเมื่อ allow_manager_edit = true และงานยังไม่จบ (ห้ามลบ/ข้ามงานบังคับ)
/// - HR: ปรับกำหนด (due_date_overridden = true) หรือมอบหมายใหม่พร้อมเหตุผลได้ แต่ห้ามลบ/ข้ามงานบังคับในแผนที่ใช้งานอยู่
/// </summary>
public sealed class PlanTaskEditor(IOnboardingDbContext db, ScopeAuthorizer auth, AuditTrail audit)
{
    public async Task<PlanTask> AddTaskAsync(int planId, AddPlanTaskRequest req, CancellationToken ct = default)
    {
        var (plan, isHr, _) = await LoadAuthorizedPlanAsync(planId, ct);

        if (string.IsNullOrWhiteSpace(req.TaskCode))
            throw Invalid.Field("taskCode", "กรุณาระบุรหัสงาน");
        if (string.IsNullOrWhiteSpace(req.Title))
            throw Invalid.Field("title", "กรุณาระบุชื่องาน");

        if (!isHr && (req.IsMandatory || req.IsBlocking))
            throw new ForbiddenException("หัวหน้างานเพิ่มได้เฉพาะงานเสริมที่ไม่ใช่งานบังคับเท่านั้น");
        if (req.IsBlocking && !req.IsMandatory)
            throw new DomainException("งานที่ขวางวันแรกต้องเป็นงานบังคับด้วย");
        if (req.AssigneeType == AssigneeType.Team && req.AssigneeTeamId is null)
            throw new DomainException("งานของทีมต้องระบุรหัสทีม");
        if (req.AssigneeType != AssigneeType.Team && req.AssigneeTeamId is not null)
            throw new DomainException("งานที่ไม่ใช่ของทีมต้องไม่ระบุรหัสทีม");

        var code = req.TaskCode.Trim();
        if (plan.Tasks.Any(t => string.Equals(t.TaskCode, code, StringComparison.OrdinalIgnoreCase)))
            throw new ConflictException($"มีงานรหัส '{code}' ในแผนนี้อยู่แล้ว");

        var task = new PlanTask
        {
            PlanId = plan.Id,
            TaskCode = code,
            Title = req.Title.Trim(),
            Description = req.Description,
            Stage = req.Stage,
            Category = req.Category,
            AssigneeType = req.AssigneeType,
            AssigneeTeamId = req.AssigneeType == AssigneeType.Team ? req.AssigneeTeamId : null,
            AssigneeEmail = req.AssigneeEmail,
            OffsetDays = req.DueDate.DayNumber - plan.NewHire.StartDate.DayNumber,
            DueDate = req.DueDate,
            DueDateOverridden = true,
            IsMandatory = isHr && req.IsMandatory,
            IsBlocking = isHr && req.IsBlocking,
            AllowManagerEdit = isHr ? (!req.IsMandatory && req.AllowManagerEdit) : true,
            RequiresHandover = req.RequiresHandover,
            RequiresUpload = req.RequiresUpload,
            DocumentType = req.DocumentType,
        };

        db.PlanTasks.Add(task);
        await db.SaveChangesAsync(ct);

        audit.Record("plan_task_added", "plan_tasks", task.Id, after: new { task.PlanId, task.TaskCode, task.DueDate });
        await db.SaveChangesAsync(ct);

        return task;
    }

    public async Task<PlanTask> UpdateTaskAsync(int planId, int taskId, UpdatePlanTaskRequest req, CancellationToken ct = default)
    {
        var (plan, isHr, isManager) = await LoadAuthorizedPlanAsync(planId, ct);

        if (string.IsNullOrWhiteSpace(req.Reason))
            throw new DomainException("กรุณาระบุเหตุผลการแก้ไขงาน");

        var task = plan.Tasks.FirstOrDefault(t => t.Id == taskId)
            ?? throw new NotFoundException("ไม่พบงานที่ต้องการแก้ไข");

        if (task.Status is PlanTaskStatus.Done or PlanTaskStatus.Received or PlanTaskStatus.Skipped)
            throw new DomainException("ไม่สามารถแก้ไขงานที่จบหรือถูกข้ามไปแล้วได้");

        if (!isHr)
        {
            if (!isManager || !task.AllowManagerEdit || task.IsMandatory)
                throw new ForbiddenException("หัวหน้างานแก้ไขได้เฉพาะงานเสริมที่ได้รับอนุญาตเท่านั้น");
        }

        var before = new { task.Title, task.DueDate, task.AssigneeType, task.AssigneeTeamId, task.AssigneeEmail };

        if (!string.IsNullOrWhiteSpace(req.Title)) task.Title = req.Title.Trim();
        if (req.Description is not null) task.Description = req.Description;

        if (req.DueDate.HasValue && req.DueDate.Value != task.DueDate)
        {
            task.DueDate = req.DueDate.Value;
            task.DueDateOverridden = true;
        }

        if (req.AssigneeType.HasValue)
        {
            if (req.AssigneeType.Value == AssigneeType.Team && req.AssigneeTeamId is null)
                throw new DomainException("งานของทีมต้องระบุรหัสทีม");
            task.AssigneeType = req.AssigneeType.Value;
            task.AssigneeTeamId = req.AssigneeType.Value == AssigneeType.Team ? req.AssigneeTeamId : null;
        }
        if (req.AssigneeEmail is not null) task.AssigneeEmail = req.AssigneeEmail;

        audit.Record("plan_task_updated", "plan_tasks", task.Id, before: before, after: new
        {
            task.Title,
            task.DueDate,
            task.DueDateOverridden,
            task.AssigneeType,
            task.AssigneeTeamId,
            task.AssigneeEmail,
            Reason = req.Reason.Trim(),
        });

        await db.SaveChangesAsync(ct);
        return task;
    }

    public async Task DeleteTaskAsync(int planId, int taskId, string reason, CancellationToken ct = default)
    {
        var (plan, isHr, _) = await LoadAuthorizedPlanAsync(planId, ct);

        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainException("กรุณาระบุเหตุผลการลบงาน");

        var task = plan.Tasks.FirstOrDefault(t => t.Id == taskId)
            ?? throw new NotFoundException("ไม่พบงานที่ต้องการลบ");

        // สเปกข้อ 12 และ T05: งานบังคับในแผนที่ใช้งานอยู่ลบไม่ได้ แม้เป็น HR
        if (task.IsMandatory)
            throw new ForbiddenException("ไม่สามารถลบงานบังคับในแผนที่กำลังใช้งานอยู่ได้");

        if (!isHr && !task.AllowManagerEdit)
            throw new ForbiddenException("หัวหน้างานลบได้เฉพาะงานเสริมที่ได้รับอนุญาตเท่านั้น");

        if (task.Status is PlanTaskStatus.Done or PlanTaskStatus.Received)
            throw new DomainException("ไม่สามารถลบงานที่ดำเนินการเสร็จแล้วได้");

        db.PlanTasks.Remove(task);
        audit.Record("plan_task_deleted", "plan_tasks", task.Id,
            before: new { task.PlanId, task.TaskCode, task.Title },
            after: new { Reason = reason.Trim() });

        await db.SaveChangesAsync(ct);
    }

    private async Task<(OnboardingPlan Plan, bool IsHr, bool IsManager)> LoadAuthorizedPlanAsync(int planId, CancellationToken ct)
    {
        auth.RequireAuthenticatedEmail();

        var plan = await db.OnboardingPlans
            .Include(p => p.NewHire)
            .Include(p => p.Tasks)
            .FirstOrDefaultAsync(p => p.Id == planId, ct)
            ?? throw new ForbiddenException();

        var isHr = await auth.HasRoleAsync(Roles.Hr, plan.ScopeId, ct);
        var isManager = await auth.IsPlanManagerAsync(planId, ct);
        if (!isHr && !isManager)
            throw new ForbiddenException();

        if (plan.Status is PlanStatus.Completed or PlanStatus.Cancelled)
            throw new DomainException("ไม่สามารถแก้ไขงานในแผนที่ปิดหรือยกเลิกไปแล้วได้");

        return (plan, isHr, isManager);
    }
}
