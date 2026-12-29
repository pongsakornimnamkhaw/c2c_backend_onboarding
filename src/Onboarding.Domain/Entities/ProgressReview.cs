using Onboarding.Domain.Enums;

namespace Onboarding.Domain.Entities;

/// <summary>
/// ประเมินระหว่างทดลองงาน (รอบวันที่ 45 / 90) และประเมินตัวเองของพนักงาน
/// ผลตัดสินรอบสุดท้ายของหัวหน้าอยู่ที่ <see cref="ProbationEvaluation"/> เหมือนเดิม
/// </summary>
public class ProgressReview
{
    public int Id { get; set; }
    public int PlanId { get; set; }
    public ReviewCheckpoint Checkpoint { get; set; }          // unique (PlanId, Checkpoint, Reviewer)
    public ReviewerType Reviewer { get; set; }
    public string Criteria { get; set; } = "[]";              // JSON คะแนนรายหัวข้อ (เก็บเป็น jsonb)
    public string Focus { get; set; } = "[]";                 // JSON เรื่องที่ตกลงพัฒนาต่อ (เก็บเป็น jsonb)
    public string? SubmittedBy { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }

    public OnboardingPlan Plan { get; set; } = null!;
}
