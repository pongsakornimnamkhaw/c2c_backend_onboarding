using Onboarding.Domain.Common;
using Onboarding.Domain.Enums;

namespace Onboarding.Domain.Entities;

/// <summary>เรื่องขอความช่วยเหลือที่พนักงานใหม่ส่งถึงฝ่ายสนับสนุน (support_requests — ไม่เก็บบันทึกลง audit_logs)</summary>
public class SupportRequest
{
    public int Id { get; set; }
    public int NewHireId { get; set; }
    public int PlanId { get; set; }
    public int TeamId { get; set; }
    public required string Topic { get; set; }
    public required string Detail { get; set; }
    public SupportRequestStatus Status { get; set; } = SupportRequestStatus.Open;
    public string? ResolutionNote { get; set; }
    public string? HandledBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }

    public NewHire NewHire { get; set; } = null!;
    public OnboardingPlan Plan { get; set; } = null!;
    public Team Team { get; set; } = null!;

    /// <summary>ฝ่ายที่รับเรื่องกดเริ่มดำเนินการ (Open -> InProgress)</summary>
    public void Start(string actorEmail, DateTimeOffset at)
    {
        if (Status != SupportRequestStatus.Open)
            throw new DomainException("รับเรื่องได้เฉพาะรายการที่อยู่ในสถานะรอรับเรื่องเท่านั้น");

        Status = SupportRequestStatus.InProgress;
        HandledBy = actorEmail;
        StartedAt = at;
    }

    /// <summary>ฝ่ายที่รับเรื่องปิดงานพร้อมคำตอบ (Open/InProgress -> Resolved)</summary>
    public void Resolve(string actorEmail, string note, DateTimeOffset at)
    {
        if (Status == SupportRequestStatus.Resolved)
            throw new DomainException("เรื่องขอความช่วยเหลือนี้ถูกปิดไปแล้ว");
        if (string.IsNullOrWhiteSpace(note))
            throw new DomainException("กรุณาระบุคำตอบหรือแนวทางแก้ไขก่อนปิดเรื่อง");

        Status = SupportRequestStatus.Resolved;
        HandledBy = actorEmail;
        ResolutionNote = note.Trim();
        StartedAt ??= at;
        ResolvedAt = at;
    }
}
