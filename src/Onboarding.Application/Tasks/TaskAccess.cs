using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auth;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Tasks;

/// <summary>โหลดงานและตัดสินว่าใครเป็นผู้รับผิดชอบ (สเปกข้อ 12)</summary>
public sealed class TaskAccess(IOnboardingDbContext db, ICurrentUser user, NewHireIdentity identity)
{
    /// <summary>ไม่พบงาน = 403 เหมือนไม่มีสิทธิ์ เพื่อไม่ให้เดารหัสงานของคนอื่นได้ (T09)</summary>
    public async Task<PlanTask> LoadAsync(int taskId, CancellationToken ct = default)
        => await db.PlanTasks
            .Include(t => t.Plan).ThenInclude(p => p.NewHire)
            .Include(t => t.AssigneeTeam)
            .Include(t => t.BlockedWaitingTeam)
            .Include(t => t.Handover)
            .Include(t => t.Documents)
            .FirstOrDefaultAsync(t => t.Id == taskId, ct)
            ?? throw new ForbiddenException();

    public static void RequireOpenPlan(OnboardingPlan plan)
    {
        if (plan.Status is PlanStatus.Completed or PlanStatus.Cancelled)
            throw new ConflictException("แผนนี้ปิดหรือยกเลิกแล้ว แก้ไขต่อไม่ได้");
    }

    public async Task<bool> IsAssigneeAsync(PlanTask task, CancellationToken ct = default)
    {
        // session จาก magic link ใช้ได้เฉพาะงานของตัวเอง ไม่ได้สิทธิ์ทีม/หัวหน้าจากอีเมลส่วนตัว
        if (user.NewHireSessionId is { } sessionId)
            return task.AssigneeType == AssigneeType.NewHire && task.Plan.NewHireId == sessionId;

        var email = user.Email;
        if (string.IsNullOrWhiteSpace(email)) return false;

        return task.AssigneeType switch
        {
            AssigneeType.Manager => Same(email, task.Plan.ManagerEmail),
            AssigneeType.Buddy => Same(email, task.Plan.BuddyEmail),
            AssigneeType.NewHire => await identity.FindAsync(ct) == task.Plan.NewHireId,
            AssigneeType.Team => Same(email, task.AssigneeEmail) || await IsTeamMemberAsync(task.AssigneeTeamId, email, ct),
            _ => false,
        };
    }

    public async Task RequireAssigneeAsync(PlanTask task, CancellationToken ct = default)
    {
        if (!await IsAssigneeAsync(task, ct)) throw new ForbiddenException();
    }

    private Task<bool> IsTeamMemberAsync(int? teamId, string email, CancellationToken ct)
        => db.TeamMembers.AsNoTracking()
            .AnyAsync(m => m.TeamId == teamId && m.EmployeeEmail.ToLower() == email.ToLower(), ct);

    private static bool Same(string a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
