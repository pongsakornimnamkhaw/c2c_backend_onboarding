using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auth;
using Onboarding.Application.Common;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Tasks;

public sealed record EmployeeDto(string FullNameTh, string? Position, string? Department, string? WorkLocation, DateOnly StartDate);

public sealed record HandoverDto(DateTimeOffset? AppointmentAt, string? PickupLocation, string? IssueNote);

public sealed record TaskListItem(
    int Id,
    int PlanId,
    string TaskCode,
    string Title,
    OnboardingStage Stage,
    string TaskKind,
    AssigneeType AssigneeType,
    string? AssigneeTeamCode,
    string? AssigneeTeamName,
    bool IsMandatory,
    bool IsBlocking,
    bool RequiresUpload,
    DateOnly DueDate,
    bool Overdue,
    PlanTaskStatus Status,
    EmployeeDto Employee,
    HandoverDto? Handover,
    BlockedDto? Blocked,
    ContactDto? Contact);

public sealed record HistoryEntry(DateTimeOffset At, string By, string Action, string? Note);

/// <summary>Query ฝั่งอ่านของกล่องงาน (สเปกข้อ 11.1 GET /api/tasks)</summary>
public sealed class TaskQueries(IOnboardingDbContext db, ICurrentUser user, NewHireIdentity identity, TimeProvider time)
{
    public const string Mine = "mine";
    public const string Team = "team";

    /// <summary>action ที่เป็นเหตุการณ์ของงาน (ไม่รวม created/updated ที่ interceptor บันทึก)</summary>
    private static readonly string[] HistoryActions =
    [
        "task_started", "task_completed", "task_skipped", "handover_scheduled", "handover_received", "issue_reported",
        "document_uploaded", "document_approved", "document_rejected", "plan_task_added", "plan_task_updated",
        "task_blocked", "task_unblocked",
    ];

    public async Task<IReadOnlyList<TaskListItem>> ListAsync(string scope, PlanTaskStatus? status, DateOnly? dueBefore, CancellationToken ct = default)
    {
        if (scope is not (Mine or Team)) throw Invalid.Field("scope", "scope ต้องเป็น mine หรือ team");

        var query = db.PlanTasks.AsNoTracking()
            .Where(t => t.Plan.Status != PlanStatus.Cancelled && t.Plan.Status != PlanStatus.Completed);
        query = scope == Mine ? await FilterMineAsync(query, ct) : FilterTeam(query);
        if (status is not null) query = query.Where(t => t.Status == status);
        if (dueBefore is not null) query = query.Where(t => t.DueDate <= dueBefore);

        var tasks = await query
            .Include(t => t.Plan).ThenInclude(p => p.NewHire)
            .Include(t => t.AssigneeTeam)
            .Include(t => t.BlockedWaitingTeam)
            .Include(t => t.Handover)
            .OrderBy(t => t.DueDate).ThenBy(t => t.Id)
            .ToListAsync(ct);

        var today = BangkokTime.Today(time);
        return [.. tasks.Select(t => ToListItem(t, today))];
    }

    public static bool IsOpen(PlanTaskStatus status)
        => status is not (PlanTaskStatus.Done or PlanTaskStatus.Received or PlanTaskStatus.Skipped);

    public static EmployeeDto ToEmployee(NewHire hire)
        => new($"{hire.FirstNameTh} {hire.LastNameTh}", hire.Position, hire.Department, hire.WorkLocation, hire.StartDate);

    public static HandoverDto? ToHandover(Handover? h)
        => h is null ? null : new(BangkokTime.Local(h.AppointmentAt), h.PickupLocation, h.IssueNote);

    /// <summary>ต้อง Include BlockedWaitingTeam มาก่อน</summary>
    public static BlockedDto? BlockedOf(PlanTask t)
        => TaskSignals.Blocked(t.BlockedReason, t.BlockedWaitingTeam?.Name, t.BlockedAt);

    /// <summary>ต้อง Include AssigneeTeam มาก่อน</summary>
    public static ContactDto? ContactOf(PlanTask t, OnboardingPlan plan)
        => TaskSignals.Contact(t.AssigneeType, t.AssigneeTeam?.ContactName, t.AssigneeTeam?.ContactNote,
            plan.ManagerName, plan.ManagerEmail, plan.BuddyName, plan.BuddyEmail);

    public static async Task<ILookup<int, HistoryEntry>> HistoryAsync(
        IOnboardingDbContext db, IReadOnlyCollection<int> taskIds, CancellationToken ct = default)
    {
        var ids = taskIds.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
        var logs = await db.AuditLogs.AsNoTracking()
            .Where(a => a.Entity == "plan_tasks" && ids.Contains(a.EntityId) && HistoryActions.Contains(a.Action))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

        return logs.ToLookup(
            a => int.Parse(a.EntityId, System.Globalization.CultureInfo.InvariantCulture),
            a => new HistoryEntry(BangkokTime.Local(a.At)!.Value, a.ActorEmail, a.Action, NoteOf(a.After)));
    }

    private static string? NoteOf(string? json)
    {
        if (json is null) return null;
        using var doc = JsonDocument.Parse(json);
        foreach (var name in new[] { "Note", "Reason" })
            if (doc.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                return value.GetString();
        return null;
    }

    private async Task<IQueryable<PlanTask>> FilterMineAsync(IQueryable<PlanTask> query, CancellationToken ct)
    {
        if (user.NewHireSessionId is { } sessionId)
            return query.Where(t => t.AssigneeType == AssigneeType.NewHire && t.Plan.NewHireId == sessionId);

        var email = RequireEmail();
        var hireId = await identity.FindAsync(ct);
        return query.Where(t =>
            (t.AssigneeType == AssigneeType.Manager && t.Plan.ManagerEmail != null && t.Plan.ManagerEmail.ToLower() == email)
            || (t.AssigneeType == AssigneeType.Buddy && t.Plan.BuddyEmail != null && t.Plan.BuddyEmail.ToLower() == email)
            || (t.AssigneeType == AssigneeType.NewHire && t.Plan.NewHireId == hireId)
            || (t.AssigneeType == AssigneeType.Team && t.AssigneeEmail != null && t.AssigneeEmail.ToLower() == email));
    }

    private IQueryable<PlanTask> FilterTeam(IQueryable<PlanTask> query)
    {
        if (user.NewHireSessionId is not null) return query.Where(t => false);

        var email = RequireEmail();
        return query.Where(t => t.AssigneeType == AssigneeType.Team
            && db.TeamMembers.Any(m => m.TeamId == t.AssigneeTeamId && m.EmployeeEmail.ToLower() == email));
    }

    private string RequireEmail()
        => string.IsNullOrWhiteSpace(user.Email) ? throw new ForbiddenException("กรุณาเข้าสู่ระบบ") : user.Email.ToLowerInvariant();

    private static TaskListItem ToListItem(PlanTask t, DateOnly today) => new(
        t.Id, t.PlanId, t.TaskCode, t.Title, t.Stage, TaskKind.Of(t.RequiresHandover, t.AssigneeType), t.AssigneeType,
        t.AssigneeTeam?.Code, t.AssigneeTeam?.Name, t.IsMandatory, t.IsBlocking, t.RequiresUpload, t.DueDate,
        IsOpen(t.Status) && t.DueDate < today, t.Status, ToEmployee(t.Plan.NewHire), ToHandover(t.Handover),
        BlockedOf(t), ContactOf(t, t.Plan));
}
