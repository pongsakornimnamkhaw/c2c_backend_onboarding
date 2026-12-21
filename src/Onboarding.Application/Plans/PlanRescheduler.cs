namespace Onboarding.Application.Plans;

/// <summary>
/// เมื่อ Manpower ส่ง new_hire.start_date_changed (สเปกหัวข้อ 10.4): คำนวณวันประเมิน/วันเตือน/กำหนดงานที่ไม่ได้แก้วันเองใหม่
/// (DueDateCalculator.Reschedule) · เก็บผลเอกสารและปัญหาเดิม · ยกเลิกนัดเดิม คืนงานรอรับเป็น in_progress
/// (PlanTask.ReturnToInProgressForReschedule) · แจ้งผู้ดูแลให้ตรวจงานที่ถูกข้ามเพราะ HR ตั้งวันเอง
/// </summary>
public class PlanRescheduler
{
    // TODO: RescheduleAsync(newHireId, newStartDate)
}
