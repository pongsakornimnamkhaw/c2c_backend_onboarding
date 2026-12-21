namespace Onboarding.Application.Notifications;

/// <summary>
/// สร้างเนื้อหาอีเมลและใส่ลง outbox (ผ่าน OutboxService พร้อม dedupe key) — ไม่ส่งตรงจาก request
/// ข้อความน้องใหม่ D-14 ต้อนรับ · D-7 สิ่งที่ต้องเตรียม · D-3 เอกสารที่ยังขาด · D-1 ข้อมูลวันแรก ·
/// สรุปงานรายวันของผู้รับผิดชอบ (1 อีเมลต่อคน) · เตือนหัวหน้าประเมินโปร
/// ตรวจวันเริ่มล่าสุดและสถานะแผนก่อนสร้างเสมอ · ตัดรายการซ้ำของผู้รับ แผน ประเภทข้อความ และรอบกำหนดเดียวกัน
/// </summary>
public class NotificationService
{
    // TODO: QueueNewHireMessage / QueueDailyDigest / QueueReadinessAlert / QueueProbationReminder
}
