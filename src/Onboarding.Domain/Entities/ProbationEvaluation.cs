using Onboarding.Domain.Enums;

namespace Onboarding.Domain.Entities;

public class ProbationEvaluation
{
    public int Id { get; set; }
    public int PlanId { get; set; }
    public int Round { get; set; } = 1;                       // unique (PlanId, Round)
    public string Criteria { get; set; } = "{}";              // JSON ผลประเมินรายหัวข้อ (เก็บเป็น jsonb)
    public ProbationResult ManagerResult { get; set; }
    public int? ExtendDays { get; set; }
    public string? ManagerComment { get; set; }
    public string? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public string? HrConfirmedBy { get; set; }
    public DateTimeOffset? HrConfirmedAt { get; set; }
    public ProbationSyncStatus SyncStatus { get; set; } = ProbationSyncStatus.Disabled;

    public OnboardingPlan Plan { get; set; } = null!;
}
