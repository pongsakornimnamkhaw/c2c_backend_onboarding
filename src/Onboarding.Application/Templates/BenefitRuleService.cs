using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Common;
using Onboarding.Application.Security;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Templates;

public sealed record BenefitRuleRequest(string Name, EmploymentType EmploymentType, int EligibleAfterDays, string? Description);

public sealed record BenefitEligibilityDto(int RuleId, string Name, DateOnly? EligibleDate, string StatusLabel, string? Description);

/// <summary>
/// กฎสวัสดิการ: วันเริ่มใช้สิทธิ์ = start_date + eligible_after_days (คำนวณใหม่เมื่อเลื่อนวันเริ่มงาน) ·
/// รายการที่ยังไม่มีกฎให้แสดง "รอ HR ยืนยัน" ไม่คาดเดาวันที่
/// </summary>
public sealed class BenefitRuleService(IOnboardingDbContext db, ScopeAuthorizer auth)
{
    public const string PendingConfirmationLabel = "รอ HR ยืนยัน";

    public async Task<List<BenefitRule>> ListAsync(EmploymentType? employmentType = null, CancellationToken ct = default)
    {
        await auth.RequireHrOrTemplateAdminAsync(ct);
        var query = db.BenefitRules.AsNoTracking();
        if (employmentType.HasValue) query = query.Where(b => b.EmploymentType == employmentType.Value);
        return await query.OrderBy(b => b.EligibleAfterDays).ThenBy(b => b.Name).ToListAsync(ct);
    }

    public async Task<BenefitRule> CreateAsync(BenefitRuleRequest req, CancellationToken ct = default)
    {
        await auth.RequireTemplateAdminAsync(ct);
        if (string.IsNullOrWhiteSpace(req.Name))
            throw Invalid.Field("name", "กรุณาระบุชื่อสวัสดิการ");
        if (req.EligibleAfterDays < 0)
            throw new DomainException("จำนวนวันเริ่มใช้สิทธิ์ต้องไม่ติดลบ");

        var rule = new BenefitRule
        {
            Name = req.Name.Trim(),
            EmploymentType = req.EmploymentType,
            EligibleAfterDays = req.EligibleAfterDays,
            Description = req.Description,
        };
        db.BenefitRules.Add(rule);
        await db.SaveChangesAsync(ct);
        return rule;
    }

    public async Task<BenefitRule> UpdateAsync(int id, BenefitRuleRequest req, CancellationToken ct = default)
    {
        await auth.RequireTemplateAdminAsync(ct);
        if (string.IsNullOrWhiteSpace(req.Name))
            throw Invalid.Field("name", "กรุณาระบุชื่อสวัสดิการ");
        if (req.EligibleAfterDays < 0)
            throw new DomainException("จำนวนวันเริ่มใช้สิทธิ์ต้องไม่ติดลบ");

        var rule = await db.BenefitRules.FirstOrDefaultAsync(b => b.Id == id, ct)
            ?? throw new NotFoundException("ไม่พบกฎสวัสดิการที่ต้องการแก้ไข");

        rule.Name = req.Name.Trim();
        rule.EmploymentType = req.EmploymentType;
        rule.EligibleAfterDays = req.EligibleAfterDays;
        rule.Description = req.Description;
        await db.SaveChangesAsync(ct);
        return rule;
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        await auth.RequireTemplateAdminAsync(ct);
        var rule = await db.BenefitRules.FirstOrDefaultAsync(b => b.Id == id, ct)
            ?? throw new NotFoundException("ไม่พบกฎสวัสดิการที่ต้องการลบ");

        db.BenefitRules.Remove(rule);
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<BenefitEligibilityDto>> CalculateEligibilityAsync(NewHire hire, CancellationToken ct = default)
    {
        var rules = await db.BenefitRules.AsNoTracking()
            .Where(b => b.EmploymentType == hire.EmploymentType)
            .OrderBy(b => b.EligibleAfterDays)
            .ThenBy(b => b.Name)
            .ToListAsync(ct);

        if (rules.Count == 0)
            return [new BenefitEligibilityDto(0, "สวัสดิการตามประเภทการจ้าง", null, PendingConfirmationLabel, null)];

        return rules.Select(r => new BenefitEligibilityDto(
            r.Id,
            r.Name,
            hire.StartDate.AddDays(r.EligibleAfterDays),
            "มีกฎรองรับ",
            r.Description)).ToList();
    }
}
