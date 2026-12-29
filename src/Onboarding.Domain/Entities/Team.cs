namespace Onboarding.Domain.Entities;

/// <summary>ฝ่ายที่รับงาน — Code (unique) คือค่าที่ใช้ใน assignee_code, Name เปลี่ยนได้โดยไม่กระทบงานเดิม</summary>
public class Team
{
    public int Id { get; set; }
    public required string Code { get; set; }                 // IT, ADMIN, SAFETY, HR, PAYROLL, TRAINING
    public required string Name { get; set; }
    public string? ContactName { get; set; }                  // ผู้ติดต่อที่แสดงคู่กับงานของฝ่าย
    public string? ContactNote { get; set; }                  // ช่องทาง เช่น เบอร์ต่อ ห้อง

    public List<TeamMember> Members { get; set; } = [];
}

/// <summary>คีย์ร่วม (TeamId, EmployeeEmail) กันเพิ่มคนซ้ำในฝ่ายเดียวกัน</summary>
public class TeamMember
{
    public int TeamId { get; set; }
    public required string EmployeeEmail { get; set; }

    public Team Team { get; set; } = null!;
}
