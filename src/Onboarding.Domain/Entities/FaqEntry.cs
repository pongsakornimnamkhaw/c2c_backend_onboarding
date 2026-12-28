namespace Onboarding.Domain.Entities;

/// <summary>คลังคำถาม-คำตอบที่ HR อนุมัติสำหรับแชตบอตช่วยเหลือพนักงาน (faq_entries)</summary>
public class FaqEntry
{
    public int Id { get; set; }
    public required string Question { get; set; }
    public required string Answer { get; set; }
    public string Keywords { get; set; } = "";
    public int? TeamId { get; set; }
    public bool IsPublished { get; set; } = true;
    public bool IsSampleData { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public Team? Team { get; set; }
}
