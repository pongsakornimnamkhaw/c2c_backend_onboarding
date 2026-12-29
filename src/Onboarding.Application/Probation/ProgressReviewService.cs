using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auditing;
using Onboarding.Application.Auth;
using Onboarding.Application.Common;
using Onboarding.Application.Security;
using Onboarding.Application.Tasks;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Probation;

public sealed record ReviewScore(string Name, int? Score, string? Evidence);

public sealed record ReviewFocus(string Criterion, string Action, string? Helper);

public sealed record ProgressReviewDto(
    ReviewCheckpoint Checkpoint,
    ReviewerType Reviewer,
    IReadOnlyList<ReviewScore> Criteria,
    IReadOnlyList<ReviewFocus> Focus,
    string? SubmittedBy,
    DateTimeOffset? SubmittedAt);

/// <summary>
/// ประเมินระหว่างทดลองงาน: หัวหน้าประเมินรอบวันที่ 45/90 · พนักงานประเมินตัวเองได้ทุกรอบ · ส่งซ้ำรอบเดิมไม่ได้
/// หัวหน้าเห็นผลประเมินตัวเองของพนักงานหลังส่งของรอบเดียวกันของตัวเองแล้วเท่านั้น (ลดอคติ)
/// </summary>
public sealed class ProgressReviewService(
    IOnboardingDbContext db,
    ICurrentUser user,
    NewHireIdentity identity,
    ScopeAuthorizer auth,
    AuditTrail audit,
    TimeProvider time)
{
    public const int MinScore = 1;
    public const int MaxScore = 5;

    public async Task<ProgressReviewDto> SubmitByManagerAsync(
        int planId,
        ReviewCheckpoint checkpoint,
        IReadOnlyList<ReviewScore>? criteria,
        IReadOnlyList<ReviewFocus>? focus,
        CancellationToken ct = default)
    {
        if (!await auth.IsPlanManagerAsync(planId, ct)) throw new ForbiddenException("เฉพาะหัวหน้าของแผนนี้เท่านั้น");
        if (checkpoint is not (ReviewCheckpoint.Day45 or ReviewCheckpoint.Day90))
            throw Invalid.Field("checkpoint", "รอบของหัวหน้าต้องเป็น day45 หรือ day90 · รอบสุดท้ายส่งที่ผลประเมินทดลองงาน");

        var scores = RequireScores(criteria);
        if (scores.Any(c => c.Evidence is null))
            throw Invalid.Field("criteria", "กรุณาใส่ตัวอย่างงานจริงให้ครบทุกหัวข้อ");

        var items = (focus ?? []).Select(f => new ReviewFocus(
            f?.Criterion?.Trim() ?? "", f?.Action?.Trim() ?? "", Trimmed(f?.Helper))).ToList();
        if (items.Any(f => f.Action.Length == 0 || scores.All(c => c.Name != f.Criterion)))
            throw Invalid.Field("focus", "เรื่องที่ต้องพัฒนาต้องระบุหัวข้อจากรายการประเมินและสิ่งที่จะทำ");

        var plan = await LoadPlanAsync(planId, ct);
        return await SaveAsync(plan, checkpoint, ReviewerType.Manager, scores, items, ct);
    }

    public async Task<ProgressReviewDto> SubmitSelfAsync(
        ReviewCheckpoint checkpoint, IReadOnlyList<ReviewScore>? criteria, CancellationToken ct = default)
    {
        var hireId = await identity.RequireAsync(ct);
        if (!Enum.IsDefined(checkpoint))
            throw Invalid.Field("checkpoint", "รอบประเมินต้องเป็น day45, day90 หรือ final");
        var scores = RequireScores(criteria);

        var planId = await CurrentPlanIdAsync(hireId, ct)
            ?? throw new ConflictException("ไม่มีแผนที่กำลังดำเนินการสำหรับประเมินตัวเอง");
        var plan = await LoadPlanAsync(planId, ct);
        return await SaveAsync(plan, checkpoint, ReviewerType.Self, scores, [], ct);
    }

    /// <summary>ผลประเมินตัวเองของผู้ที่ล็อกอินอยู่ (ไม่รวมของหัวหน้า)</summary>
    public async Task<IReadOnlyList<ProgressReviewDto>> GetMineAsync(CancellationToken ct = default)
    {
        var hireId = await identity.RequireAsync(ct);
        var planId = await CurrentPlanIdAsync(hireId, ct);
        if (planId is null) return [];

        var (rows, name) = await LoadReviewsAsync(planId.Value, ct);
        return [.. rows.Where(r => r.Reviewer == ReviewerType.Self).Select(r => ToDto(r, name))];
    }

    /// <summary>ทุกรอบของแผน เรียงตามเวลา · หัวหน้าของแผน หรือ HR ในขอบเขต</summary>
    public async Task<IReadOnlyList<ProgressReviewDto>> GetForPlanAsync(int planId, CancellationToken ct = default)
    {
        auth.RequireAuthenticatedEmail();
        var plan = await db.OnboardingPlans.AsNoTracking()
            .Include(p => p.Evaluations)
            .FirstOrDefaultAsync(p => p.Id == planId, ct)
            ?? throw new ForbiddenException();
        var isManager = await auth.IsPlanManagerAsync(planId, ct);
        if (!isManager && !await auth.HasRoleAsync(Roles.Hr, plan.ScopeId, ct)) throw new ForbiddenException();

        var (rows, name) = await LoadReviewsAsync(planId, ct);
        var reviews = rows.Select(r => ToDto(r, name)).ToList();

        // ผลรอบสุดท้ายของหัวหน้ามาจากผลประเมินทดลองงานรอบล่าสุดที่ให้คะแนนครบ
        if (plan.Evaluations.OrderByDescending(e => e.Round).FirstOrDefault() is { } final
            && Deserialize<ProbationCriterion>(final.Criteria) is { Count: > 0 } items
            && items.All(c => c.Score is not null))
        {
            reviews.Add(new ProgressReviewDto(
                ReviewCheckpoint.Final,
                ReviewerType.Manager,
                [.. items.Select(c => new ReviewScore(c.Name, c.Score, c.Comment))],
                [],
                final.SubmittedBy,
                BangkokTime.Local(final.SubmittedAt)));
        }

        if (isManager)
        {
            var done = reviews.Where(r => r.Reviewer == ReviewerType.Manager).Select(r => r.Checkpoint).ToHashSet();
            if (plan.Evaluations.Count > 0) done.Add(ReviewCheckpoint.Final);
            reviews = [.. reviews.Where(r => r.Reviewer == ReviewerType.Manager || done.Contains(r.Checkpoint))];
        }

        return [.. reviews.OrderBy(r => r.SubmittedAt)];
    }

    private static IReadOnlyList<ReviewScore> RequireScores(IReadOnlyList<ReviewScore>? criteria)
    {
        var scores = (criteria ?? []).Select(c => new ReviewScore(c?.Name?.Trim() ?? "", c?.Score, Trimmed(c?.Evidence))).ToList();
        if (scores.Count != ProbationService.CriteriaCount
            || scores.Any(c => c.Name.Length == 0)
            || scores.Select(c => c.Name).Distinct(StringComparer.Ordinal).Count() != scores.Count)
            throw Invalid.Field("criteria", $"ต้องประเมินให้ครบ {ProbationService.CriteriaCount} หัวข้อ");
        if (scores.Any(c => c.Score is not (>= MinScore and <= MaxScore)))
            throw Invalid.Field("criteria", $"ต้องให้คะแนน {MinScore}–{MaxScore} ครบทุกหัวข้อ");
        return scores;
    }

    private async Task<OnboardingPlan> LoadPlanAsync(int planId, CancellationToken ct)
    {
        var plan = await db.OnboardingPlans.AsNoTracking()
            .Include(p => p.NewHire)
            .FirstOrDefaultAsync(p => p.Id == planId, ct)
            ?? throw new ForbiddenException();
        TaskAccess.RequireOpenPlan(plan);
        if (plan.ProbationDueDate is null) throw new DomainException("แผนนี้ไม่มีการทดลองงาน");
        return plan;
    }

    private Task<int?> CurrentPlanIdAsync(int hireId, CancellationToken ct)
        => db.OnboardingPlans.AsNoTracking()
            .Where(p => p.NewHireId == hireId && p.Status != PlanStatus.Cancelled)
            .OrderByDescending(p => p.Id)
            .Select(p => (int?)p.Id)
            .FirstOrDefaultAsync(ct);

    private async Task<ProgressReviewDto> SaveAsync(
        OnboardingPlan plan,
        ReviewCheckpoint checkpoint,
        ReviewerType reviewer,
        IReadOnlyList<ReviewScore> scores,
        IReadOnlyList<ReviewFocus> focus,
        CancellationToken ct)
    {
        if (await db.ProgressReviews.AnyAsync(r => r.PlanId == plan.Id && r.Checkpoint == checkpoint && r.Reviewer == reviewer, ct))
            throw new ConflictException("ส่งผลประเมินรอบนี้ไปแล้ว");

        var review = new ProgressReview
        {
            PlanId = plan.Id,
            Checkpoint = checkpoint,
            Reviewer = reviewer,
            Criteria = JsonSerializer.Serialize(scores, JsonSerializerOptions.Web),
            Focus = JsonSerializer.Serialize(focus, JsonSerializerOptions.Web),
            SubmittedBy = user.ActorEmail,
            SubmittedAt = time.GetUtcNow(),
        };
        db.ProgressReviews.Add(review);
        // ไม่เก็บคะแนนหรือข้อความลง audit_logs
        audit.Record("progress_review_submitted", "onboarding_plans", plan.Id,
            after: new { Checkpoint = checkpoint.ToString(), Reviewer = reviewer.ToString() });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.ProgressReviews.Remove(review);
            if (await db.ProgressReviews.AsNoTracking().AnyAsync(r => r.PlanId == plan.Id && r.Checkpoint == checkpoint && r.Reviewer == reviewer, ct))
                throw new ConflictException("ส่งผลประเมินรอบนี้ไปแล้ว");
            throw;
        }
        return ToDto(review, $"{plan.NewHire.FirstNameTh} {plan.NewHire.LastNameTh}");
    }

    private async Task<(List<ProgressReview> Rows, string EmployeeName)> LoadReviewsAsync(int planId, CancellationToken ct)
    {
        var rows = await db.ProgressReviews.AsNoTracking().Where(r => r.PlanId == planId).OrderBy(r => r.Id).ToListAsync(ct);
        var name = await db.OnboardingPlans.AsNoTracking()
            .Where(p => p.Id == planId)
            .Select(p => p.NewHire.FirstNameTh + " " + p.NewHire.LastNameTh)
            .FirstAsync(ct);
        return (rows, name);
    }

    /// <summary>ผลประเมินตัวเองแสดงเป็นชื่อพนักงาน ไม่ส่งรหัส session หรืออีเมลส่วนตัวออกไป</summary>
    private static ProgressReviewDto ToDto(ProgressReview r, string employeeName) => new(
        r.Checkpoint,
        r.Reviewer,
        Deserialize<ReviewScore>(r.Criteria),
        Deserialize<ReviewFocus>(r.Focus),
        r.Reviewer == ReviewerType.Self ? employeeName : r.SubmittedBy,
        BangkokTime.Local(r.SubmittedAt));

    private static List<T> Deserialize<T>(string json)
        => json.TrimStart().StartsWith('[') ? JsonSerializer.Deserialize<List<T>>(json, JsonSerializerOptions.Web) ?? [] : [];

    private static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
