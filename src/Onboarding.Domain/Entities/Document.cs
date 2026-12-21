using Onboarding.Domain.Enums;

namespace Onboarding.Domain.Entities;

/// <summary>เอกสารที่น้องใหม่ส่ง — ส่งใหม่ = เพิ่มแถวใหม่ในงานเดิม ไม่ทับของเก่า</summary>
public class Document
{
    public int Id { get; set; }
    public int PlanTaskId { get; set; }
    public required string DocType { get; set; }
    public required string StorageKey { get; set; }           // unique
    public required string FileName { get; set; }
    public required string Mime { get; set; }
    public long SizeBytes { get; set; }
    public DocumentStatus Status { get; set; } = DocumentStatus.Uploaded;
    public string? RejectReason { get; set; }
    public string? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }

    public PlanTask PlanTask { get; set; } = null!;
}
