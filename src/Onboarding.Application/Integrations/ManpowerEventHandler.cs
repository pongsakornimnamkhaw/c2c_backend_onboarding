using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Common;
using Onboarding.Application.Plans;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Integrations;

public sealed record ManpowerEmployeePayload(
    string ManpowerEmployeeId,
    string? ManpowerRequestId,
    string FirstNameTh,
    string LastNameTh,
    string? FirstNameEn,
    string? LastNameEn,
    string? NationalId,
    string? Phone,
    string? PersonalEmail,
    EmploymentType EmploymentType,
    DateOnly StartDate,
    DateOnly? HiredDate,
    string? Department,
    string? Position,
    string? WorkLocation,
    string? ManagerEmail,
    string? ManagerName,
    string? ScopeId);

public sealed record ManpowerInboundEvent(
    string EventId,
    string EventType,
    DateTimeOffset OccurredAt,
    ManpowerEmployeePayload Employee,
    string? CancelReason = null);

public sealed record ManpowerEventResult(bool Duplicate, int? NewHireId, int? PlanId, PlanStatus? PlanStatus);

/// <summary>
/// รับ event จาก Manpower (new_hire.accepted / start_date_changed / cancelled · สเปกข้อ 9.1):
/// idempotent ด้วย inbound_events.event_id · ไม่มี template → ตอบ 202 และสร้างแผน needs_template ·
/// start_date_changed หรือ cancelled ก่อน accepted → 409 ConflictException ให้ Manpower retry
/// </summary>
public sealed class ManpowerEventHandler(
    IOnboardingDbContext db,
    INationalIdEncryptor encryptor,
    PlanGenerator planGenerator,
    PlanRescheduler planRescheduler,
    PlanCancellation planCancellation,
    TimeProvider time)
{
    public async Task<ManpowerEventResult> HandleAsync(ManpowerInboundEvent evt, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(evt.EventId))
            throw new DomainException("eventId ห้ามว่าง");
        if (evt.Employee is null)
            throw Invalid.Field("employee", "กรุณาระบุข้อมูลพนักงาน");
        if (string.IsNullOrWhiteSpace(evt.Employee.ManpowerEmployeeId))
            throw Invalid.Field("employee.manpowerEmployeeId", "กรุณาระบุรหัสพนักงานจาก Manpower");

        var existingEvent = await db.InboundEvents.AsNoTracking()
            .FirstOrDefaultAsync(e => e.EventId == evt.EventId, ct);
        if (existingEvent is not null)
            return new ManpowerEventResult(Duplicate: true, existingEvent.NewHireId, null, null);

        var now = time.GetUtcNow();

        return evt.EventType switch
        {
            InboundEventTypes.Accepted => await HandleAcceptedAsync(evt, now, ct),
            InboundEventTypes.StartDateChanged => await HandleStartDateChangedAsync(evt, now, ct),
            InboundEventTypes.Cancelled => await HandleCancelledAsync(evt, now, ct),
            _ => throw new DomainException($"ไม่รองรับ eventType '{evt.EventType}'"),
        };
    }

    private async Task<ManpowerEventResult> HandleAcceptedAsync(ManpowerInboundEvent evt, DateTimeOffset now, CancellationToken ct)
    {
        var p = evt.Employee;
        if (string.IsNullOrWhiteSpace(p.FirstNameTh))
            throw Invalid.Field("employee.firstNameTh", "กรุณาระบุชื่อพนักงานภาษาไทย");
        if (string.IsNullOrWhiteSpace(p.LastNameTh))
            throw Invalid.Field("employee.lastNameTh", "กรุณาระบุนามสกุลพนักงานภาษาไทย");
        var hire = await db.NewHires.FirstOrDefaultAsync(n => n.ManpowerEmployeeId == p.ManpowerEmployeeId, ct);
        var existingPlan = hire is null ? null : await db.OnboardingPlans.AsNoTracking()
            .FirstOrDefaultAsync(x => x.NewHireId == hire.Id && x.Status != PlanStatus.Completed && x.Status != PlanStatus.Cancelled, ct);

        // แผนยังเปิดอยู่ = ไม่แตะข้อมูลเดิม (เปลี่ยนวันเริ่มงานต้องมาทาง start_date_changed)
        // ไม่มีแผนเปิด (คนใหม่ หรือรับซ้ำหลังยกเลิก) = ข้อมูลใน event คือข้อมูลล่าสุด
        if (existingPlan is null)
        {
            if (hire is null)
            {
                hire = new NewHire { ManpowerEmployeeId = p.ManpowerEmployeeId.Trim(), FirstNameTh = p.FirstNameTh, LastNameTh = p.LastNameTh };
                db.NewHires.Add(hire);
            }
            Apply(hire, p);
            await db.SaveChangesAsync(ct);
        }

        var plan = existingPlan ?? await planGenerator.GenerateAsync(
            hire!.Id,
            p.ManagerEmail?.Trim().ToLowerInvariant(),
            p.ManagerName,
            p.ScopeId,
            ct);

        db.InboundEvents.Add(new InboundEvent
        {
            EventId = evt.EventId,
            NewHireId = hire!.Id,
            EventType = evt.EventType,
            ReceivedAt = now,
            ProcessedAt = time.GetUtcNow(),
            Result = plan.Status.ToString(),
        });
        await db.SaveChangesAsync(ct);

        return new ManpowerEventResult(Duplicate: false, hire.Id, plan.Id, plan.Status);
    }

    private void Apply(NewHire hire, ManpowerEmployeePayload p)
    {
        hire.ManpowerRequestId = p.ManpowerRequestId;
        hire.FirstNameTh = p.FirstNameTh.Trim();
        hire.LastNameTh = p.LastNameTh.Trim();
        hire.FirstNameEn = p.FirstNameEn;
        hire.LastNameEn = p.LastNameEn;
        hire.NationalIdEncrypted = string.IsNullOrWhiteSpace(p.NationalId) ? null : encryptor.Encrypt(p.NationalId);
        hire.Phone = p.Phone;
        hire.PersonalEmail = p.PersonalEmail?.Trim().ToLowerInvariant();
        hire.EmploymentType = p.EmploymentType;
        hire.StartDate = p.StartDate;
        hire.HiredDate = p.HiredDate;
        hire.Department = p.Department;
        hire.Position = p.Position;
        hire.WorkLocation = p.WorkLocation;
    }

    private async Task<ManpowerEventResult> HandleStartDateChangedAsync(ManpowerInboundEvent evt, DateTimeOffset now, CancellationToken ct)
    {
        var hire = await db.NewHires.AsNoTracking()
            .FirstOrDefaultAsync(n => n.ManpowerEmployeeId == evt.Employee.ManpowerEmployeeId, ct)
            ?? throw new ConflictException("ยังไม่พบข้อมูลพนักงานจากเหตุการณ์ new_hire.accepted กรุณาส่งใหม่ภายหลัง");

        var result = await planRescheduler.RescheduleAsync(hire.Id, evt.Employee.StartDate, ct);

        db.InboundEvents.Add(new InboundEvent
        {
            EventId = evt.EventId,
            NewHireId = hire.Id,
            EventType = evt.EventType,
            ReceivedAt = now,
            ProcessedAt = time.GetUtcNow(),
            Result = $"rescheduled:{result.NewStartDate:yyyy-MM-dd}",
        });
        await db.SaveChangesAsync(ct);

        return new ManpowerEventResult(Duplicate: false, hire.Id, result.PlanId, PlanStatus.Active);
    }

    private async Task<ManpowerEventResult> HandleCancelledAsync(ManpowerInboundEvent evt, DateTimeOffset now, CancellationToken ct)
    {
        var hire = await db.NewHires.AsNoTracking()
            .FirstOrDefaultAsync(n => n.ManpowerEmployeeId == evt.Employee.ManpowerEmployeeId, ct)
            ?? throw new ConflictException("ยังไม่พบข้อมูลพนักงานจากเหตุการณ์ new_hire.accepted กรุณาส่งใหม่ภายหลัง");

        var plan = await db.OnboardingPlans.AsNoTracking()
            .FirstOrDefaultAsync(p => p.NewHireId == hire.Id && p.Status != PlanStatus.Completed && p.Status != PlanStatus.Cancelled, ct)
            ?? throw new NotFoundException("ไม่พบแผนที่กำลังดำเนินการสำหรับพนักงานคนนี้");

        await planCancellation.CancelAsync(plan.Id, evt.CancelReason ?? "ยกเลิกการรับเข้าจาก Manpower", ct);

        db.InboundEvents.Add(new InboundEvent
        {
            EventId = evt.EventId,
            NewHireId = hire.Id,
            EventType = evt.EventType,
            ReceivedAt = now,
            ProcessedAt = time.GetUtcNow(),
            Result = "cancelled",
        });
        await db.SaveChangesAsync(ct);

        return new ManpowerEventResult(Duplicate: false, hire.Id, plan.Id, PlanStatus.Cancelled);
    }
}
