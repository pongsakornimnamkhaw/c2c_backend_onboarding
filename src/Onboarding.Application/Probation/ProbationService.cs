using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auditing;
using Onboarding.Application.Common;
using Onboarding.Application.Outbox;
using Onboarding.Application.Plans;
using Onboarding.Application.Security;
using Onboarding.Application.Tasks;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Probation;

/// <summary>หัวข้อประเมิน — สเปกข้อ 19 ข้อ 10 ยังไม่ยืนยันชื่อหัวข้อและสเกลคะแนน จึงบังคับเฉพาะชื่อครบ 4 ข้อ</summary>
public sealed record ProbationCriterion(string Name, int? Score, string? Comment);

public sealed record ProbationResultDto(
    int Id,
    int Round,
    ProbationResult Result,
    ProbationSyncStatus SyncStatus,
    PlanStatus PlanStatus,
    DateOnly? ProbationDueDate,
    IReadOnlyList<string> OpenMandatoryTasks);

/// <summary>
/// หัวหน้าส่งผลประเมิน 4 ข้อ → HR ยืนยัน → บันทึก outbox ในธุรกรรมเดียวกัน
/// extend = เลื่อนวันครบกำหนดและเปิดรอบใหม่ · ส่งเฉพาะผลที่ HR ยืนยัน
/// </summary>
public sealed class ProbationService(
    IOnboardingDbContext db,
    ICurrentUser user,
    ScopeAuthorizer auth,
    AuditTrail audit,
    OutboxService outbox,
    IManpowerClient manpower,
    TimeProvider time)
{
    public const int CriteriaCount = 4;

    public static string DedupeKey(int evaluationId) => $"probation:{evaluationId}";

    public async Task<ProbationEvaluation> SubmitAsync(
        int planId,
        IReadOnlyList<ProbationCriterion>? criteria,
        ProbationResult result,
        int? extendDays,
        string? comment,
        CancellationToken ct = default)
    {
        if (!await auth.IsPlanManagerAsync(planId, ct)) throw new ForbiddenException("เฉพาะหัวหน้าของแผนนี้เท่านั้น");

        var plan = await db.OnboardingPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planId, ct)
            ?? throw new ForbiddenException();

        if (criteria is null
            || criteria.Count != CriteriaCount
            || criteria.Any(c => c is null || string.IsNullOrWhiteSpace(c.Name))
            || criteria.Select(c => c.Name.Trim()).Distinct(StringComparer.Ordinal).Count() != criteria.Count)
            throw Invalid.Field("criteria", $"ต้องประเมินให้ครบ {CriteriaCount} หัวข้อ");
        if (criteria.Any(c => c.Score is not (>= ProgressReviewService.MinScore and <= ProgressReviewService.MaxScore)))
            throw Invalid.Field("criteria", $"รอบตัดสินผลต้องให้คะแนน {ProgressReviewService.MinScore}–{ProgressReviewService.MaxScore} ครบ {CriteriaCount} หัวข้อ");
        if (result == ProbationResult.Extend && extendDays is not > 0)
            throw Invalid.Field("extendDays", "การขยายเวลาต้องระบุจำนวนวันมากกว่า 0");
        if (plan.Status != PlanStatus.Active || plan.ProbationDueDate is null)
            throw new DomainException("แผนนี้ไม่อยู่ในสถานะที่ประเมินทดลองงานได้");

        var previous = await db.ProbationEvaluations.AsNoTracking().Where(e => e.PlanId == planId).ToListAsync(ct);
        if (previous.Any(e => e.HrConfirmedBy is null))
            throw new ConflictException("มีผลประเมินที่รอ HR ยืนยันอยู่แล้ว");
        // ผลผ่าน/ไม่ผ่านที่ยืนยันแล้วเป็นผลสุดท้าย (แผนอาจยังเปิดอยู่เพราะงานบังคับค้าง)
        if (previous.Any(e => e.ManagerResult != ProbationResult.Extend))
            throw new ConflictException("HR ยืนยันผลประเมินของแผนนี้แล้ว");

        var evaluation = new ProbationEvaluation
        {
            PlanId = planId,
            Round = previous.Select(e => e.Round).DefaultIfEmpty(0).Max() + 1,
            Criteria = JsonSerializer.Serialize(criteria, JsonSerializerOptions.Web),
            ManagerResult = result,
            ExtendDays = result == ProbationResult.Extend ? extendDays : null,
            ManagerComment = comment?.Trim(),
            SubmittedBy = user.ActorEmail,
            SubmittedAt = time.GetUtcNow(),
        };
        db.ProbationEvaluations.Add(evaluation);
        audit.Record("probation_submitted", "onboarding_plans", planId, after: new { evaluation.Round, Result = result.ToString() });
        await db.SaveChangesAsync(ct);
        return evaluation;
    }

    public async Task<ProbationResultDto> ConfirmAsync(int planId, int evaluationId, CancellationToken ct = default)
    {
        var plan = await db.OnboardingPlans
            .Include(p => p.NewHire)
            .Include(p => p.Tasks)
            .FirstOrDefaultAsync(p => p.Id == planId, ct)
            ?? throw new ForbiddenException();
        await auth.RequireHrScopeAsync(plan.ScopeId, ct);

        var evaluation = await db.ProbationEvaluations.FirstOrDefaultAsync(e => e.Id == evaluationId && e.PlanId == planId, ct)
            ?? throw new NotFoundException("ไม่พบผลประเมินของแผนนี้");

        // ยืนยันซ้ำ = คืนผลเดิม ไม่สร้างรายการส่งซ้ำ (T08)
        if (evaluation.HrConfirmedBy is not null) return ToDto(evaluation, plan, []);
        if (plan.Status != PlanStatus.Active) throw new ConflictException("แผนนี้ปิดหรือยกเลิกแล้ว");

        var now = time.GetUtcNow();
        evaluation.HrConfirmedBy = user.ActorEmail;
        evaluation.HrConfirmedAt = now;
        // ปิดการส่งอยู่: เก็บ disabled และไม่สร้าง outbox เพื่อไม่ให้ส่งย้อนหลังเมื่อเปิดใช้ (สเปกข้อ 9.2)
        evaluation.SyncStatus = manpower.IsEnabled ? ProbationSyncStatus.Pending : ProbationSyncStatus.Disabled;

        var endDate = plan.ProbationDueDate ?? DueDateCalculator.ProbationDueDate(plan.NewHire.StartDate, plan.ProbationDays ?? DueDateCalculator.DefaultProbationDays);
        DateOnly? extendedUntil = null;
        IReadOnlyList<PlanTask> openTasks = [];

        if (evaluation.ManagerResult == ProbationResult.Extend)
        {
            var days = evaluation.ExtendDays!.Value;
            plan.ProbationDays = (plan.ProbationDays ?? DueDateCalculator.DefaultProbationDays) + days;
            plan.ProbationDueDate = extendedUntil = endDate.AddDays(days);
            foreach (var task in ProbationTasks(plan))
            {
                task.OffsetDays += days;
                task.DueDate = task.DueDate.AddDays(days);
            }
        }
        else
        {
            foreach (var task in ProbationTasks(plan).Where(t => !t.RequiresHandover))
            {
                if (task.Status != PlanTaskStatus.InProgress) task.Start();
                task.Complete(user.ActorEmail, now);
            }
            openTasks = await PlanClosure.TryCloseAsync(db, plan, probationDecidedNow: true, ct);
        }

        if (manpower.IsEnabled)
        {
            var message = new ProbationResultMessage(
                Guid.Empty,   // dispatcher ใช้ OutboxMessage.Id เป็น eventId
                plan.NewHire.ManpowerEmployeeId,
                plan.NewHire.ManpowerRequestId,
                evaluation.ManagerResult switch { ProbationResult.Pass => "passed", ProbationResult.Fail => "failed", _ => "extended" },
                endDate,
                extendedUntil,
                user.ActorEmail,
                now);
            await outbox.EnqueueAsync(OutboxTypes.ManpowerProbationResult,
                JsonSerializer.Serialize(message, JsonSerializerOptions.Web), DedupeKey(evaluation.Id), ct);
        }

        audit.Record("probation_confirmed", "onboarding_plans", plan.Id,
            after: new { evaluation.Round, Result = evaluation.ManagerResult.ToString(), PlanStatus = plan.Status.ToString() });
        await db.SaveChangesAsync(ct);
        return ToDto(evaluation, plan, openTasks);
    }

    private static IEnumerable<PlanTask> ProbationTasks(OnboardingPlan plan)
        => plan.Tasks.Where(t => t.Stage == OnboardingStage.Probation && TaskQueries.IsOpen(t.Status));

    private static ProbationResultDto ToDto(ProbationEvaluation e, OnboardingPlan plan, IReadOnlyList<PlanTask> open) => new(
        e.Id, e.Round, e.ManagerResult, e.SyncStatus, plan.Status, plan.ProbationDueDate, [.. open.Select(t => t.TaskCode)]);
}
