using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Tasks;

/// <summary>
/// ปิดแผนเมื่องานบังคับจบครบ (ทั่วไป = done, ส่งมอบ = received) และถ้ามีทดลองงาน
/// HR ต้องยืนยันผลผ่านหรือไม่ผ่านแล้ว (สเปกข้อ 10.2) — ผู้เรียกเป็นคน SaveChanges
/// </summary>
public static class PlanClosure
{
    public static async Task<IReadOnlyList<PlanTask>> TryCloseAsync(
        IOnboardingDbContext db, OnboardingPlan plan, bool probationDecidedNow = false, CancellationToken ct = default)
    {
        var tasks = await db.PlanTasks.Where(t => t.PlanId == plan.Id).ToListAsync(ct);
        var open = tasks
            .Where(t => t.IsMandatory && t.Status is not (PlanTaskStatus.Done or PlanTaskStatus.Received))
            .ToList();

        if (plan.Status != PlanStatus.Active || open.Count > 0) return open;

        var decided = plan.ProbationDueDate is null || probationDecidedNow || await db.ProbationEvaluations.AnyAsync(
            e => e.PlanId == plan.Id && e.HrConfirmedBy != null && e.ManagerResult != ProbationResult.Extend, ct);
        if (decided) plan.Status = PlanStatus.Completed;

        return open;
    }
}
