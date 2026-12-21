namespace Onboarding.Domain.Entities;

/// <summary>ข้อมูลวันแรก — แยกตามแม่แบบ + สถานที่ทำงาน (+ แผนกถ้ามี)</summary>
public class FirstDayInfo
{
    public int Id { get; set; }
    public int? TemplateId { get; set; }
    public string? Department { get; set; }
    public string? WorkLocation { get; set; }
    public TimeOnly? ArrivalTime { get; set; }
    public string? Location { get; set; }
    public string? DressCode { get; set; }
    public string? ContactNote { get; set; }

    public OnboardingTemplate? Template { get; set; }
}
