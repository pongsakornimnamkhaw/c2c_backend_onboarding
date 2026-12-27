using Onboarding.Domain.Enums;

namespace Onboarding.Domain.Entities;

/// <summary>พนักงานใหม่ที่ได้รับจาก Manpower</summary>
public class NewHire
{
    public int Id { get; set; }
    public required string ManpowerEmployeeId { get; set; }   // unique
    public string? ManpowerRequestId { get; set; }
    public required string FirstNameTh { get; set; }
    public required string LastNameTh { get; set; }
    public string? FirstNameEn { get; set; }
    public string? LastNameEn { get; set; }
    public string? NationalIdEncrypted { get; set; }          // เข้ารหัสระดับคอลัมน์ ห้าม log
    public string? Phone { get; set; }
    public string? PersonalEmail { get; set; }
    public string? CompanyEmail { get; set; }                 // null จนกว่า IT จะเปิดให้ (unique เมื่อไม่ null)
    public string? AuthentikSub { get; set; }                 // SSO Identity ถาวรจาก Authentik (unique เมื่อไม่ null)
    public EmploymentType EmploymentType { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly? HiredDate { get; set; }
    public string? Department { get; set; }
    public string? Position { get; set; }
    public string? WorkLocation { get; set; }                 // office | site
    public DateTimeOffset? PdpaAcceptedAt { get; set; }       // เวลาที่ยินยอม PDPA · null = ยังไม่ยินยอม (สเปกข้อ 15)

    public List<OnboardingPlan> Plans { get; set; } = [];
}
