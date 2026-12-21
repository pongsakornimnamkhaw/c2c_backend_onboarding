namespace Onboarding.Domain.Entities;

/// <summary>ค่าของ user_roles.role</summary>
public static class Roles
{
    public const string Hr = "HR";
    public const string TemplateAdmin = "TEMPLATE_ADMIN";
}

/// <summary>assignee_code ที่ไม่ใช่รหัสใน teams</summary>
public static class AssigneeCodes
{
    /// <summary>หัวหน้าของเจ้าของแผน — ต้องหาตัวคนจาก manager_email ตอนมอบหมาย</summary>
    public const string Manager = "MANAGER";

    /// <summary>พนักงานใหม่เอง (เช่น อัปโหลดเอกสาร รายงานตัว)</summary>
    public const string NewHire = "NEW_HIRE";

    /// <summary>Buddy ของเจ้าของแผน — หาตัวคนจาก buddy_email</summary>
    public const string Buddy = "BUDDY";

    /// <summary>งานที่ระบบทำเอง เช่น เปิดประเมินวันที่ 112</summary>
    public const string System = "SYSTEM";
}
