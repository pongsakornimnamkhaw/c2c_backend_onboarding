namespace Onboarding.Application.Plans;

/// <summary>
/// ยกเลิกก่อนเริ่มงาน (new_hire.cancelled): เก็บเหตุผล · แผนเป็น cancelled · งานค้างเป็น skipped (PlanTask.SkipBecausePlanCancelled — ข้ามได้แม้เป็นงานบังคับ เพราะทั้งแผนถูกยกเลิก) ·
/// หยุดแจ้งเตือน · เพิกถอน magic link และ session · แจ้งทีมตรวจการคืนอุปกรณ์และสิทธิ์ · ป้องกันการแก้ต่อ
/// </summary>
public class PlanCancellation
{
    // TODO: CancelAsync(planId, reason)
}
