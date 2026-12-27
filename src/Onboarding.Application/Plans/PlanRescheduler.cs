using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auditing;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Plans;

public sealed record RescheduleResult(
    int PlanId,
    DateOnly OldStartDate,
    DateOnly NewStartDate,
    DateOnly? NewProbationDueDate,
    IReadOnlyList<int> SkippedOverriddenTaskIds,
    IReadOnlyList<int> ResetHandoverTaskIds);

/// <summary>
/// เลื่อนวันเริ่มงาน (new_hire.start_date_changed · สเปกข้อ 10.4 และ T07):
/// คำนวณวันประเมิน/กำหนดงานที่ไม่ได้แก้วันเองใหม่ · เก็บผลเอกสารและปัญหาเดิม · ยกเลิกนัดเดิมและคืนงานรอรับเป็น in_progress
/// </summary>
public sealed class PlanRescheduler(IOnboardingDbContext db, AuditTrail audit)
{
    public async Task<RescheduleResult> RescheduleAsync(int newHireId, DateOnly newStartDate, CancellationToken ct = default)
    {
        var hire = await db.NewHires.FirstOrDefaultAsync(n => n.Id == newHireId, ct)
            ?? throw new NotFoundException("ไม่พบข้อมูลพนักงานใหม่");

        var plan = await db.OnboardingPlans
            .Include(p => p.Tasks)
            .ThenInclude(t => t.Handover)
            .FirstOrDefaultAsync(p => p.NewHireId == newHireId && p.Status != PlanStatus.Completed && p.Status != PlanStatus.Cancelled, ct)
            ?? throw new NotFoundException("ไม่พบแผนที่กำลังดำเนินการสำหรับพนักงานคนนี้");

        if (plan.CheckedInAt is not null)
            throw new DomainException("ไม่สามารถเลื่อนวันเริ่มงานหลังพนักงานรายงานตัวแล้ว");

        var oldStartDate = hire.StartDate;
        hire.StartDate = newStartDate;

        if (plan.ProbationDays is > 0)
            plan.ProbationDueDate = DueDateCalculator.ProbationDueDate(newStartDate, plan.ProbationDays.Value);

        var skippedOverridden = DueDateCalculator.Reschedule(plan.Tasks, newStartDate);

        var resetHandovers = new List<int>();
        foreach (var task in plan.Tasks.Where(t => t.Status == PlanTaskStatus.ReadyForPickup))
        {
            task.ReturnToInProgressForReschedule();
            if (task.Handover is not null)
            {
                task.Handover.AppointmentAt = null;
                task.Handover.PickupLocation = null;
                task.Handover.ReadyAt = null;
            }
            resetHandovers.Add(task.Id);
        }

        audit.Record("plan_rescheduled", "onboarding_plans", plan.Id,
            before: new { StartDate = oldStartDate },
            after: new
            {
                StartDate = newStartDate,
                plan.ProbationDueDate,
                SkippedOverriddenCount = skippedOverridden.Count,
                ResetHandoverCount = resetHandovers.Count,
            });

        await db.SaveChangesAsync(ct);

        return new RescheduleResult(
            plan.Id,
            oldStartDate,
            newStartDate,
            plan.ProbationDueDate,
            skippedOverridden.Select(t => t.Id).ToList(),
            resetHandovers);
    }
}
