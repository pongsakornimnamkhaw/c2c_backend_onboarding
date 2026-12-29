using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Security;

/// <summary>
/// ตรวจสิทธิ์ฝั่งเซิร์ฟเวอร์จาก user_roles (role + scope_id) · team_members · หัวหน้า/Buddy ของแผน
/// ไม่มีสิทธิ์ให้โยน ForbiddenException (403) โดยไม่เปิดเผยว่า resource มีอยู่หรือไม่ (สเปกข้อ 12 และ T09)
/// </summary>
public sealed class ScopeAuthorizer(IOnboardingDbContext db, ICurrentUser currentUser)
{
    public const string AllScopes = "*";

    public string RequireAuthenticatedEmail()
        => !string.IsNullOrWhiteSpace(currentUser.Email)
            ? currentUser.Email
            : throw new ForbiddenException("กรุณาเข้าสู่ระบบก่อนดำเนินการ");

    public async Task<bool> HasRoleAsync(string role, string? scopeId = null, CancellationToken ct = default)
    {
        var email = currentUser.Email;
        if (string.IsNullOrWhiteSpace(email)) return false;

        var lower = email.ToLowerInvariant();
        return await db.UserRoles.AsNoTracking()
            .AnyAsync(r => r.EmployeeEmail.ToLower() == lower
                && r.Role == role
                && (scopeId == null || r.ScopeId == AllScopes || r.ScopeId == scopeId), ct);
    }

    public async Task RequireTemplateAdminAsync(CancellationToken ct = default)
    {
        if (!await HasRoleAsync(Roles.TemplateAdmin, null, ct))
            throw new ForbiddenException("เฉพาะผู้ดูแลแม่แบบเท่านั้นที่ดำเนินการนี้ได้");
    }

    /// <summary>ดูข้อมูลกลาง (ทีม แม่แบบ สวัสดิการ วันแรก): HR ขอบเขตใดก็ได้ หรือผู้ดูแลแม่แบบ</summary>
    public async Task RequireHrOrTemplateAdminAsync(CancellationToken ct = default)
    {
        if (!await HasRoleAsync(Roles.Hr, null, ct) && !await HasRoleAsync(Roles.TemplateAdmin, null, ct))
            throw new ForbiddenException();
    }

    public async Task RequireHrScopeAsync(string? scopeId, CancellationToken ct = default)
    {
        if (!await HasRoleAsync(Roles.Hr, scopeId, ct))
            throw new ForbiddenException("ไม่มีสิทธิ์จัดการข้อมูลในขอบเขตนี้");
    }

    public async Task<IReadOnlyList<string>> GetHrScopesAsync(CancellationToken ct = default)
    {
        var lower = RequireAuthenticatedEmail().ToLowerInvariant();
        return await db.UserRoles.AsNoTracking()
            .Where(r => r.EmployeeEmail.ToLower() == lower && r.Role == Roles.Hr)
            .Select(r => r.ScopeId)
            .Distinct()
            .ToListAsync(ct);
    }

    public async Task RequireCanViewPlanAsync(int planId, CancellationToken ct = default)
    {
        var email = RequireAuthenticatedEmail();
        var plan = await db.OnboardingPlans.AsNoTracking()
            .Where(p => p.Id == planId)
            .Select(p => new
            {
                p.ScopeId,
                p.ManagerEmail,
                p.BuddyEmail,
                p.NewHire.PersonalEmail,
                p.NewHire.CompanyEmail,
            })
            .FirstOrDefaultAsync(ct)
            ?? throw new ForbiddenException();

        if (EmailEquals(email, plan.PersonalEmail) ||
            EmailEquals(email, plan.CompanyEmail) ||
            EmailEquals(email, plan.ManagerEmail) ||
            EmailEquals(email, plan.BuddyEmail))
            return;

        if (await HasRoleAsync(Roles.Hr, plan.ScopeId, ct))
            return;

        var lower = email.ToLowerInvariant();
        var isAssignedTeamMember = await db.PlanTasks.AsNoTracking()
            .Where(t => t.PlanId == planId && t.AssigneeType == AssigneeType.Team && t.AssigneeTeamId != null)
            .AnyAsync(t => db.TeamMembers.Any(m => m.TeamId == t.AssigneeTeamId && m.EmployeeEmail.ToLower() == lower), ct);

        if (!isAssignedTeamMember)
            throw new ForbiddenException();
    }

    public async Task RequireCanReviewDocumentAsync(int documentId, CancellationToken ct = default)
    {
        var scopeId = await db.Documents.AsNoTracking()
            .Where(d => d.Id == documentId)
            .Select(d => d.PlanTask.Plan.ScopeId)
            .FirstOrDefaultAsync(ct);

        if (scopeId is null && !await db.Documents.AsNoTracking().AnyAsync(d => d.Id == documentId, ct))
            throw new ForbiddenException();

        await RequireHrScopeAsync(scopeId, ct);
    }

    public async Task RequireCanDownloadDocumentAsync(int documentId, CancellationToken ct = default)
    {
        var email = RequireAuthenticatedEmail();
        var doc = await db.Documents.AsNoTracking()
            .Where(d => d.Id == documentId)
            .Select(d => new
            {
                d.PlanTask.Plan.ScopeId,
                d.PlanTask.Plan.NewHire.PersonalEmail,
                d.PlanTask.Plan.NewHire.CompanyEmail,
            })
            .FirstOrDefaultAsync(ct)
            ?? throw new ForbiddenException();

        if (EmailEquals(email, doc.PersonalEmail) || EmailEquals(email, doc.CompanyEmail))
            return;

        await RequireHrScopeAsync(doc.ScopeId, ct);
    }

    public async Task<bool> IsPlanManagerAsync(int planId, CancellationToken ct = default)
    {
        var email = currentUser.Email;
        if (string.IsNullOrWhiteSpace(email)) return false;

        var managerEmail = await db.OnboardingPlans.AsNoTracking()
            .Where(p => p.Id == planId)
            .Select(p => p.ManagerEmail)
            .FirstOrDefaultAsync(ct);

        return EmailEquals(email, managerEmail);
    }

    private static bool EmailEquals(string a, string? b)
        => b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
