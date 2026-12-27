using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auditing;
using Onboarding.Domain.Common;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Plans;

/// <summary>
/// ยกเลิกก่อนเริ่มงาน (new_hire.cancelled · สเปกข้อ 10.4 และ T10):
/// แผนเป็น cancelled · งานค้างเป็น skipped (ข้ามได้แม้เป็นงานบังคับ) · เพิกถอน magic link · บันทึกเหตุผล
/// </summary>
public sealed class PlanCancellation(IOnboardingDbContext db, TimeProvider time, AuditTrail audit)
{
    public async Task CancelAsync(int planId, string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainException("กรุณาระบุเหตุผลการยกเลิกแผน");

        var plan = await db.OnboardingPlans
            .Include(p => p.Tasks)
            .FirstOrDefaultAsync(p => p.Id == planId, ct)
            ?? throw new NotFoundException("ไม่พบแผนที่ต้องการยกเลิก");

        if (plan.Status is PlanStatus.Completed or PlanStatus.Cancelled)
            throw new DomainException("ไม่สามารถยกเลิกแผนที่ปิดหรือยกเลิกไปแล้วได้");

        var now = time.GetUtcNow();
        var oldStatus = plan.Status;
        plan.Status = PlanStatus.Cancelled;

        foreach (var task in plan.Tasks)
            task.SkipBecausePlanCancelled();

        // เพิกถอน magic link token ที่ยังไม่ถูกใช้งานทั้งหมดของพนักงานคนนี้ (T10)
        var unusedTokens = await db.MagicLinkTokens
            .Where(t => t.NewHireId == plan.NewHireId && t.UsedAt == null)
            .ToListAsync(ct);

        var activeTokens = unusedTokens.Where(t => t.ExpiresAt > now).ToList();
        foreach (var token in activeTokens)
            token.ExpiresAt = now;

        audit.Record("plan_cancelled", "onboarding_plans", plan.Id,
            before: new { Status = oldStatus },
            after: new { plan.Status, Reason = reason.Trim(), RevokedTokens = activeTokens.Count });

        await db.SaveChangesAsync(ct);
    }
}
