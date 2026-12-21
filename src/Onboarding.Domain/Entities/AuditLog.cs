namespace Onboarding.Domain.Entities;

/// <summary>ประวัติการเปลี่ยนแปลง — Before/After เก็บเฉพาะส่วนที่จำเป็น ห้ามมีรหัสผ่าน ลิงก์เข้าใช้ หรือเนื้อไฟล์</summary>
public class AuditLog
{
    public long Id { get; set; }
    public required string ActorEmail { get; set; }
    public required string Action { get; set; }
    public required string Entity { get; set; }               // ชื่อตาราง เช่น plan_tasks
    public required string EntityId { get; set; }
    public string? Before { get; set; }                       // JSON
    public string? After { get; set; }                        // JSON
    public DateTimeOffset At { get; set; }
}
