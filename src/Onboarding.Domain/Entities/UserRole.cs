namespace Onboarding.Domain.Entities;

/// <summary>สิทธิ์ผู้ใช้ — 1 แถวต่อ (อีเมล, บทบาท, ขอบเขต) ถอนสิทธิ์ทีละอย่างได้</summary>
public class UserRole
{
    public int Id { get; set; }
    public required string EmployeeEmail { get; set; }
    public required string Role { get; set; }                 // ดู Roles
    public required string ScopeId { get; set; }              // HQ, SITE-A ...
}
