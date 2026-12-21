using Onboarding.Domain.Enums;

namespace Onboarding.Domain.Entities;

public class BenefitRule
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public EmploymentType EmploymentType { get; set; }
    public int EligibleAfterDays { get; set; }                // นับจาก start_date (วิธีนับรอ HR ยืนยัน)
    public string? Description { get; set; }
}
