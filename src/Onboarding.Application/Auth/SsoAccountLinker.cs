using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Auth;

public sealed record UserIdentity(
    string Email,
    IReadOnlyList<string> HrScopes,
    bool IsTemplateAdmin,
    IReadOnlyList<string> Teams,
    bool IsManager,
    bool IsBuddy,
    int? NewHireId);

/// <summary>
/// จับคู่ผู้ใช้ SSO (Authentik, OIDC) กับตัวตนในระบบด้วยอีเมลบริษัท: HR (user_roles), ทีม (team_members),
/// หัวหน้า/Buddy ของแผน, หรือน้องใหม่ (company_email) · อีเมลไม่ตรงกับใครเลย = เข้าระบบไม่ได้
/// </summary>
public sealed class SsoAccountLinker(IOnboardingDbContext db)
{
    /// <param name="authentikSub">claim sub จาก Authentik — ผูกถาวรกับน้องใหม่ครั้งแรกที่เข้าด้วยอีเมลบริษัท</param>
    public async Task<UserIdentity?> ResolveAsync(string email, string? authentikSub, CancellationToken ct = default)
    {
        var normalized = email.Trim().ToLowerInvariant();

        var roles = await db.UserRoles.AsNoTracking()
            .Where(r => r.EmployeeEmail.ToLower() == normalized)
            .Select(r => new { r.Role, r.ScopeId })
            .ToListAsync(ct);
        var teams = await db.TeamMembers.AsNoTracking()
            .Where(m => m.EmployeeEmail.ToLower() == normalized)
            .Select(m => m.Team.Code)
            .ToListAsync(ct);
        var openPlans = db.OnboardingPlans.AsNoTracking()
            .Where(p => p.Status != PlanStatus.Completed && p.Status != PlanStatus.Cancelled);
        var isManager = await openPlans.AnyAsync(p => p.ManagerEmail != null && p.ManagerEmail.ToLower() == normalized, ct);
        var isBuddy = await openPlans.AnyAsync(p => p.BuddyEmail != null && p.BuddyEmail.ToLower() == normalized, ct);
        var hire = await db.NewHires.FirstOrDefaultAsync(n => n.CompanyEmail != null && n.CompanyEmail.ToLower() == normalized, ct);

        if (roles.Count == 0 && teams.Count == 0 && !isManager && !isBuddy && hire is null) return null;

        if (hire is not null && hire.AuthentikSub is null && !string.IsNullOrWhiteSpace(authentikSub))
        {
            hire.AuthentikSub = authentikSub;
            await db.SaveChangesAsync(ct);
        }

        return new UserIdentity(
            normalized,
            [.. roles.Where(r => r.Role == Roles.Hr).Select(r => r.ScopeId).Order(StringComparer.Ordinal)],
            roles.Any(r => r.Role == Roles.TemplateAdmin),
            [.. teams.Order(StringComparer.Ordinal)],
            isManager,
            isBuddy,
            hire?.Id);
    }
}
