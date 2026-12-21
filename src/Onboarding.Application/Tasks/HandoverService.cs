namespace Onboarding.Application.Tasks;

/// <summary>
/// นัดรับอุปกรณ์ · พนักงานรายงานตัวแล้วจึงยืนยันรับ (เฉพาะของตนเอง) · แจ้งปัญหา (ต้องมีเหตุผล)
/// ห้ามใช้ปุ่มจบงานทั่วไปแทนการรับของ · กดซ้ำต้องไม่สร้าง handover ซ้ำ
/// กติกาเปลี่ยนสถานะอยู่ที่ PlanTask (Domain): Start / MarkReadyForPickup / Receive / ReportIssue / Complete — service นี้ตรวจสิทธิ์ ความเป็นเจ้าของงาน และบันทึก Handover แล้วเรียก method เหล่านั้น
/// </summary>
public class HandoverService
{
    // TODO: ReadyForPickup / CheckIn / Receive / ReportIssue
}
