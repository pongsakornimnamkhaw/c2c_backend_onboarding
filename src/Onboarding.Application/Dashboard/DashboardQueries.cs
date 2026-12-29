using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auditing;
using Onboarding.Application.Common;
using Onboarding.Application.Plans;
using Onboarding.Application.Probation;
using Onboarding.Application.Security;
using Onboarding.Application.Tasks;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Dashboard;

public sealed record TeamCount(string Team, int Count);

public sealed record ProbationDue(int NewHireId, int PlanId, string FullNameTh, DateOnly DueDate);

public sealed record DashboardSummary(
    int TotalNewHires,
    int Ready,
    int Preparing,
    int NeedsAttention,
    IReadOnlyList<TeamCount> OverdueByTeam,
    int ReadyForPickup,
    int Received,
    int IssueReported,
    int DocumentsAwaitingReview,
    IReadOnlyList<ProbationDue> ProbationDueSoon,
    int NeedsTemplate,
    int NeedsReview,
    int DeadOutbox);

public sealed record DashboardTask(
    int Id, string Title, string? TeamCode, string? TeamName, AssigneeType AssigneeType, DateOnly DueDate, PlanTaskStatus Status, bool Done,
    BlockedDto? Blocked, ContactDto? Contact);

public sealed record NewHireListItem(
    int NewHireId,
    int PlanId,
    string ManpowerEmployeeId,
    string FullNameTh,
    string? Position,
    string? Department,
    string? WorkLocation,
    DateOnly StartDate,
    PlanStatus PlanStatus,
    string Readiness,
    int DoneCount,
    int TotalCount,
    int OverdueCount,
    IReadOnlyList<DashboardTask> Tasks);

public sealed record DocumentInfo(int Id, int PlanTaskId, string DocType, string FileName, DocumentStatus Status, string? RejectReason);

public sealed record EvaluationInfo(
    int Id, int Round, ProbationResult ManagerResult, string Criteria, int? ExtendDays, string? ManagerComment,
    string? SubmittedBy, string? HrConfirmedBy, string SyncStatus);

public sealed record NewHireDetail(
    NewHireListItem Summary,
    string? NationalId,
    string? Phone,
    string? PersonalEmail,
    string? CompanyEmail,
    DateTimeOffset? CheckedInAt,
    DateTimeOffset? PdpaAcceptedAt,
    DateOnly? ProbationDueDate,
    string? ManagerEmail,
    string? BuddyEmail,
    IReadOnlyList<DocumentInfo> Documents,
    IReadOnlyList<EvaluationInfo> Evaluations,
    IReadOnlyList<HistoryEntry> History);

/// <summary>Query ฝั่งอ่านของ HR Dashboard (สเปกหัวข้อ 5) กรองตามขอบเขต user_roles เสมอ</summary>
public sealed class DashboardQueries(
    IOnboardingDbContext db,
    ScopeAuthorizer auth,
    AuditTrail audit,
    Lazy<INationalIdEncryptor> encryptor,   // สร้างเมื่อต้องถอดรหัสจริง: ตัว encryptor ล้มถ้ายังไม่ตั้งกุญแจ
    TimeProvider time)
{
    public const string Ready = "ready";
    public const string Preparing = "preparing";
    public const string NeedsAttention = "needs_attention";

    public async Task<DashboardSummary> GetSummaryAsync(CancellationToken ct = default)
    {
        var plans = await LoadScopedPlansAsync(ct);
        var today = BangkokTime.Today(time);
        var tasks = plans.SelectMany(p => p.Tasks).ToList();
        var readiness = plans.Select(p => ReadinessOf(p, today)).ToList();
        var planIds = plans.Select(p => p.Id).ToList();

        var awaiting = await db.Documents.AsNoTracking()
            .CountAsync(d => d.Status == DocumentStatus.Uploaded && planIds.Contains(d.PlanTask.PlanId), ct);
        var decidedPlanIds = (await db.ProbationEvaluations.AsNoTracking()
            .Where(e => planIds.Contains(e.PlanId) && e.HrConfirmedBy != null && e.ManagerResult != ProbationResult.Extend)
            .Select(e => e.PlanId)
            .Distinct()
            .ToListAsync(ct)).ToHashSet();
        var dead = await db.OutboxMessages.AsNoTracking().CountAsync(m => m.Status == OutboxStatus.Dead, ct);

        return new DashboardSummary(
            plans.Count,
            readiness.Count(r => r == Ready),
            readiness.Count(r => r == Preparing),
            readiness.Count(r => r == NeedsAttention),
            [.. tasks.Where(t => IsOverdue(t, today))
                .GroupBy(t => t.AssigneeTeam?.Code ?? SnakeName(t.AssigneeType))
                .Select(g => new TeamCount(g.Key, g.Count()))
                .OrderByDescending(t => t.Count).ThenBy(t => t.Team, StringComparer.Ordinal)],
            tasks.Count(t => t.RequiresHandover && t.Status == PlanTaskStatus.ReadyForPickup),
            tasks.Count(t => t.Status == PlanTaskStatus.Received),
            tasks.Count(t => t.Status == PlanTaskStatus.IssueReported),
            awaiting,
            [.. plans.Where(p => p.ProbationDueDate is { } due
                    && DueDateCalculator.ProbationAlertDate(p.NewHire.StartDate, due) <= today
                    && !decidedPlanIds.Contains(p.Id))
                .Select(p => new ProbationDue(p.NewHireId, p.Id, FullName(p.NewHire), p.ProbationDueDate!.Value))
                .OrderBy(p => p.DueDate)],
            plans.Count(p => p.Status == PlanStatus.NeedsTemplate),
            plans.Count(p => p.Status == PlanStatus.NeedsReview),
            dead);
    }

    public async Task<IReadOnlyList<NewHireListItem>> GetNewHiresAsync(CancellationToken ct = default)
    {
        var plans = await LoadScopedPlansAsync(ct);
        var today = BangkokTime.Today(time);
        return [.. plans.OrderBy(p => p.NewHire.StartDate).ThenBy(p => p.Id).Select(p => ToListItem(p, today))];
    }

    public async Task<NewHireDetail> GetNewHireAsync(int newHireId, CancellationToken ct = default)
    {
        var plan = await db.OnboardingPlans.AsNoTracking()
            .Include(p => p.NewHire)
            .Include(p => p.Tasks).ThenInclude(t => t.AssigneeTeam)
            .Include(p => p.Tasks).ThenInclude(t => t.BlockedWaitingTeam)
            .Include(p => p.Tasks).ThenInclude(t => t.Documents)
            .Include(p => p.Evaluations)
            .Where(p => p.NewHireId == newHireId)
            .OrderByDescending(p => p.Id)
            .FirstOrDefaultAsync(ct)
            ?? throw new ForbiddenException();
        await auth.RequireHrScopeAsync(plan.ScopeId, ct);

        var hire = plan.NewHire;
        var taskIds = plan.Tasks.Select(t => t.Id).ToList();
        var history = await TaskQueries.HistoryAsync(db, taskIds, ct);

        var keys = plan.Evaluations.Select(e => ProbationService.DedupeKey(e.Id)).ToList();
        var sent = await db.OutboxMessages.AsNoTracking()
            .Where(m => m.DedupeKey != null && keys.Contains(m.DedupeKey))
            .Select(m => new { m.DedupeKey, m.Status })
            .ToListAsync(ct);

        string? nationalId = null;
        if (hire.NationalIdEncrypted is not null)
        {
            nationalId = encryptor.Value.Decrypt(hire.NationalIdEncrypted);
            audit.Record("national_id_viewed", "new_hires", hire.Id);   // บันทึกว่าใครดู ไม่บันทึกค่า
            await db.SaveChangesAsync(ct);
        }

        return new NewHireDetail(
            ToListItem(plan, BangkokTime.Today(time)),
            nationalId,
            hire.Phone,
            hire.PersonalEmail,
            hire.CompanyEmail,
            BangkokTime.Local(plan.CheckedInAt),
            BangkokTime.Local(hire.PdpaAcceptedAt),
            plan.ProbationDueDate,
            plan.ManagerEmail,
            plan.BuddyEmail,
            [.. plan.Tasks.SelectMany(t => t.Documents).OrderBy(d => d.Id)
                .Select(d => new DocumentInfo(d.Id, d.PlanTaskId, d.DocType, d.FileName, d.Status, d.RejectReason))],
            [.. plan.Evaluations.OrderBy(e => e.Round).Select(e => new EvaluationInfo(
                e.Id, e.Round, e.ManagerResult, e.Criteria, e.ExtendDays, e.ManagerComment, e.SubmittedBy, e.HrConfirmedBy,
                sent.FirstOrDefault(m => m.DedupeKey == ProbationService.DedupeKey(e.Id)) is { } m
                    ? m.Status switch { OutboxStatus.Sent => "sent", OutboxStatus.Dead => "failed", _ => "pending" }
                    : SnakeName(e.SyncStatus)))],
            [.. taskIds.SelectMany(id => history[id]).OrderBy(h => h.At)]);
    }

    /// <summary>
    /// ความพร้อมก่อนเริ่มงาน (สเปกข้อ 10.2): งานขวางวันแรกทั่วไปต้อง done ส่วนงานส่งมอบต้องนัดรับหรือรับแล้ว
    /// ไม่มีงานขวางให้ตรวจ = ยังไม่แสดงว่าพร้อม
    /// </summary>
    public static string ReadinessOf(OnboardingPlan plan, DateOnly today)
    {
        if (plan.Status != PlanStatus.Active
            || plan.Tasks.Any(t => IsOverdue(t, today) || IsBlocked(t) || t.Status == PlanTaskStatus.IssueReported))
            return NeedsAttention;

        var blocking = plan.Tasks.Where(t => t.IsBlocking).ToList();
        return blocking.Count > 0 && blocking.All(IsReady) ? Ready : Preparing;
    }

    public static bool IsReady(PlanTask t) => t.RequiresHandover
        ? t.Status is PlanTaskStatus.ReadyForPickup or PlanTaskStatus.Received
        : t.Status == PlanTaskStatus.Done;

    public static bool IsBlocked(PlanTask t) => t.BlockedAt is not null && TaskQueries.IsOpen(t.Status);

    /// <summary>งานส่งมอบที่ลงนัดแล้วไม่นับว่าเลยกำหนดของฝั่งทีม</summary>
    public static bool IsOverdue(PlanTask t, DateOnly today)
        => TaskQueries.IsOpen(t.Status) && t.Status != PlanTaskStatus.ReadyForPickup && t.DueDate < today;

    private static NewHireListItem ToListItem(OnboardingPlan p, DateOnly today) => new(
        p.NewHireId, p.Id, p.NewHire.ManpowerEmployeeId, FullName(p.NewHire), p.NewHire.Position, p.NewHire.Department,
        p.NewHire.WorkLocation, p.NewHire.StartDate, p.Status, ReadinessOf(p, today),
        p.Tasks.Count(t => t.Status is PlanTaskStatus.Done or PlanTaskStatus.Received),
        p.Tasks.Count(t => t.Status != PlanTaskStatus.Skipped),
        p.Tasks.Count(t => IsOverdue(t, today)),
        [.. p.Tasks.OrderBy(t => t.DueDate).ThenBy(t => t.Id).Select(t => new DashboardTask(
            t.Id, t.Title, t.AssigneeTeam?.Code, t.AssigneeTeam?.Name, t.AssigneeType, t.DueDate, t.Status,
            t.Status is PlanTaskStatus.Done or PlanTaskStatus.Received,
            TaskQueries.BlockedOf(t), TaskQueries.ContactOf(t, p)))]);

    private async Task<List<OnboardingPlan>> LoadScopedPlansAsync(CancellationToken ct)
    {
        var scopes = await auth.GetHrScopesAsync(ct);
        if (scopes.Count == 0) throw new ForbiddenException("เฉพาะ HR เท่านั้น");
        var all = scopes.Contains(ScopeAuthorizer.AllScopes);

        return await db.OnboardingPlans.AsNoTracking()
            .Include(p => p.NewHire)
            .Include(p => p.Tasks).ThenInclude(t => t.AssigneeTeam)
            .Include(p => p.Tasks).ThenInclude(t => t.BlockedWaitingTeam)
            .Where(p => p.Status != PlanStatus.Cancelled && p.Status != PlanStatus.Completed)
            .Where(p => all || (p.ScopeId != null && scopes.Contains(p.ScopeId)))
            .ToListAsync(ct);
    }

    private static string FullName(NewHire n) => $"{n.FirstNameTh} {n.LastNameTh}";

    private static string SnakeName(Enum value)
        => System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());
}
