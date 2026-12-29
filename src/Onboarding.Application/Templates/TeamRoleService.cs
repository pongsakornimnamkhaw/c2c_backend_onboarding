using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Common;
using Onboarding.Application.Security;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;

namespace Onboarding.Application.Templates;

public sealed record TeamRequest(string Code, string Name);
public sealed record UserRoleRequest(string EmployeeEmail, string Role, string ScopeId);

/// <summary>จัดการทีม (IT/ADMIN/PAYROLL/SAFETY/TRAINING/HR), สมาชิกทีม และสิทธิ์ผู้ใช้ (user_roles)</summary>
public sealed class TeamRoleService(IOnboardingDbContext db, ScopeAuthorizer auth)
{
    public async Task<List<Team>> ListTeamsAsync(CancellationToken ct = default)
    {
        await auth.RequireHrOrTemplateAdminAsync(ct);
        return await db.Teams.AsNoTracking().Include(t => t.Members).OrderBy(t => t.Code).ToListAsync(ct);
    }

    public async Task<Team> CreateTeamAsync(TeamRequest req, CancellationToken ct = default)
    {
        await auth.RequireTemplateAdminAsync(ct);
        if (string.IsNullOrWhiteSpace(req.Code))
            throw Invalid.Field("code", "กรุณาระบุรหัสทีม");
        if (string.IsNullOrWhiteSpace(req.Name))
            throw Invalid.Field("name", "กรุณาระบุชื่อทีม");

        var code = req.Code.Trim().ToUpperInvariant();
        if (await db.Teams.AnyAsync(t => t.Code == code, ct))
            throw new ConflictException($"มีทีมรหัส '{code}' อยู่ในระบบแล้ว");

        var team = new Team { Code = code, Name = req.Name.Trim() };
        db.Teams.Add(team);
        await db.SaveChangesAsync(ct);
        return team;
    }

    public async Task AddMemberAsync(int teamId, string employeeEmail, CancellationToken ct = default)
    {
        await auth.RequireTemplateAdminAsync(ct);
        if (string.IsNullOrWhiteSpace(employeeEmail))
            throw Invalid.Field("employeeEmail", "กรุณาระบุอีเมลพนักงาน");

        var email = employeeEmail.Trim().ToLowerInvariant();
        if (!await db.Teams.AnyAsync(t => t.Id == teamId, ct))
            throw new NotFoundException("ไม่พบทีมที่ระบุ");

        if (await db.TeamMembers.AnyAsync(m => m.TeamId == teamId && m.EmployeeEmail == email, ct))
            return;

        db.TeamMembers.Add(new TeamMember { TeamId = teamId, EmployeeEmail = email });
        await db.SaveChangesAsync(ct);
    }

    public async Task RemoveMemberAsync(int teamId, string employeeEmail, CancellationToken ct = default)
    {
        await auth.RequireTemplateAdminAsync(ct);
        if (string.IsNullOrWhiteSpace(employeeEmail))
            throw Invalid.Field("employeeEmail", "กรุณาระบุอีเมลพนักงาน");

        var email = employeeEmail.Trim().ToLowerInvariant();
        var member = await db.TeamMembers.FirstOrDefaultAsync(m => m.TeamId == teamId && m.EmployeeEmail == email, ct)
            ?? throw new NotFoundException("ไม่พบสมาชิกในทีมนี้");

        db.TeamMembers.Remove(member);
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<UserRole>> ListUserRolesAsync(CancellationToken ct = default)
    {
        await auth.RequireTemplateAdminAsync(ct);
        return await db.UserRoles.AsNoTracking().OrderBy(r => r.EmployeeEmail).ThenBy(r => r.Role).ToListAsync(ct);
    }

    public async Task<UserRole> GrantRoleAsync(UserRoleRequest req, CancellationToken ct = default)
    {
        await auth.RequireTemplateAdminAsync(ct);
        if (string.IsNullOrWhiteSpace(req.EmployeeEmail))
            throw Invalid.Field("employeeEmail", "กรุณาระบุอีเมลพนักงาน");
        if (string.IsNullOrWhiteSpace(req.Role))
            throw Invalid.Field("role", "กรุณาระบุบทบาท");
        if (string.IsNullOrWhiteSpace(req.ScopeId))
            throw Invalid.Field("scopeId", "กรุณาระบุขอบเขตสิทธิ์");

        var email = req.EmployeeEmail.Trim().ToLowerInvariant();
        var role = req.Role.Trim().ToUpperInvariant();
        var scopeId = req.ScopeId.Trim();

        if (role is not (Roles.Hr or Roles.TemplateAdmin))
            throw new DomainException($"ไม่รองรับบทบาท '{role}'");

        var existing = await db.UserRoles.FirstOrDefaultAsync(
            r => r.EmployeeEmail == email && r.Role == role && r.ScopeId == scopeId, ct);
        if (existing is not null) return existing;

        var entity = new UserRole { EmployeeEmail = email, Role = role, ScopeId = scopeId };
        db.UserRoles.Add(entity);
        await db.SaveChangesAsync(ct);
        return entity;
    }

    public async Task RevokeRoleAsync(int userRoleId, CancellationToken ct = default)
    {
        await auth.RequireTemplateAdminAsync(ct);
        var entity = await db.UserRoles.FirstOrDefaultAsync(r => r.Id == userRoleId, ct)
            ?? throw new NotFoundException("ไม่พบสิทธิ์ที่ต้องการเพิกถอน");

        db.UserRoles.Remove(entity);
        await db.SaveChangesAsync(ct);
    }
}
