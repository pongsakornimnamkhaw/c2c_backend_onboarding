using Onboarding.Domain.Enums;

namespace Onboarding.Domain.Entities;

/// <summary>แม่แบบ onboarding — แก้แล้วสร้างแถวใหม่ (version+1) เพื่อไม่กระทบแผนที่สร้างไปแล้ว</summary>
public class OnboardingTemplate
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public EmploymentType EmploymentType { get; set; }
    public int Version { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public bool HasProbation { get; set; }
    public int? ProbationDays { get; set; }                   // ค่าเริ่มต้นตามสเปก 119

    public List<TemplateTask> Tasks { get; set; } = [];
}
