using Onboarding.Domain.Enums;

namespace Onboarding.Domain.Entities;

/// <summary>ความรู้สึกของพนักงานใหม่ในแต่ละช่วงเวลา (pulse_responses — ไม่คิดคะแนนผ่านโปร หัวหน้าไม่เห็น และไม่ลง audit_logs)</summary>
public class PulseResponse
{
    public int Id { get; set; }
    public int PlanId { get; set; }
    public PulseMoment Moment { get; set; }          // unique (PlanId, Moment)
    public int Mood { get; set; }                    // 1–5
    public string? Comment { get; set; }
    public bool WantsContact { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }

    public OnboardingPlan Plan { get; set; } = null!;
}
