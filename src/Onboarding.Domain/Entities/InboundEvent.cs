namespace Onboarding.Domain.Entities;

/// <summary>เหตุการณ์ที่รับจาก Manpower — EventId เป็น PK เพื่อกันประมวลผลซ้ำ (idempotency)</summary>
public class InboundEvent
{
    public required string EventId { get; set; }
    public int? NewHireId { get; set; }
    public required string EventType { get; set; }            // new_hire.accepted | start_date_changed | cancelled
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public string? Result { get; set; }

    public NewHire? NewHire { get; set; }
}

public static class InboundEventTypes
{
    public const string Accepted = "new_hire.accepted";
    public const string StartDateChanged = "new_hire.start_date_changed";
    public const string Cancelled = "new_hire.cancelled";
}
