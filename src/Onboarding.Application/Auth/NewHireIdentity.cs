using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Domain.Common;

namespace Onboarding.Application.Auth;

/// <summary>ผู้ใช้ปัจจุบันคือน้องใหม่คนไหน: session จาก magic link ก่อน แล้วจึงจับคู่อีเมล (บริษัท → ส่วนตัว)</summary>
public sealed class NewHireIdentity(IOnboardingDbContext db, ICurrentUser user)
{
    public async Task<int?> FindAsync(CancellationToken ct = default)
    {
        if (user.NewHireSessionId is { } sessionId) return sessionId;
        if (string.IsNullOrWhiteSpace(user.Email)) return null;

        var email = user.Email.ToLowerInvariant();
        var byCompany = await db.NewHires
            .Where(n => n.CompanyEmail != null && n.CompanyEmail.ToLower() == email)
            .Select(n => (int?)n.Id)
            .FirstOrDefaultAsync(ct);
        if (byCompany is not null) return byCompany;

        // อีเมลส่วนตัวไม่ unique: ถ้าตรงกันหลายคนถือว่าระบุตัวไม่ได้
        var byPersonal = await db.NewHires
            .Where(n => n.PersonalEmail != null && n.PersonalEmail.ToLower() == email)
            .Select(n => n.Id)
            .Take(2)
            .ToListAsync(ct);
        return byPersonal.Count == 1 ? byPersonal[0] : null;
    }

    public async Task<int> RequireAsync(CancellationToken ct = default)
        => await FindAsync(ct) ?? throw new ForbiddenException("เฉพาะพนักงานใหม่เจ้าของแผนเท่านั้น");
}
