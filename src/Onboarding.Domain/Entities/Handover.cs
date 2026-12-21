namespace Onboarding.Domain.Entities;

/// <summary>การส่งมอบอุปกรณ์ — 1 งานมีได้ 1 รายการ (PK = PlanTaskId)</summary>
public class Handover
{
    public int PlanTaskId { get; set; }
    public DateTimeOffset? AppointmentAt { get; set; }
    public string? PickupLocation { get; set; }
    public string? PreparedBy { get; set; }
    public DateTimeOffset? ReadyAt { get; set; }
    public string? ReceivedBy { get; set; }
    public DateTimeOffset? ReceivedAt { get; set; }
    public string? IssueNote { get; set; }

    public PlanTask PlanTask { get; set; } = null!;
}
