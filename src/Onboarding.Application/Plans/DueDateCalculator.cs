using Onboarding.Domain.Entities;

namespace Onboarding.Application.Plans;

/// <summary>
/// สูตรวันตามสเปกหัวข้อ 10.3 — ใช้วันปฏิทิน (DateOnly) เขตเวลา Asia/Bangkok
/// วันเริ่มงานคือวันที่ 1 (offset 0) · วัน/วันหยุดทำการรอ HR ยืนยัน
/// </summary>
public static class DueDateCalculator
{
    public const int DefaultProbationDays = 119;
    public const int ProbationAlertLeadDays = 7;

    /// <summary>start_date + offset_days</summary>
    public static DateOnly TaskDueDate(DateOnly startDate, int offsetDays) => startDate.AddDays(offsetDays);

    /// <summary>start_date + (probation_days - 1)</summary>
    public static DateOnly ProbationDueDate(DateOnly startDate, int probationDays)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(probationDays, 1);
        return startDate.AddDays(probationDays - 1);
    }

    /// <summary>max(start_date, probation_due_date - 7)</summary>
    public static DateOnly ProbationAlertDate(DateOnly startDate, DateOnly probationDueDate)
    {
        var alert = probationDueDate.AddDays(-ProbationAlertLeadDays);
        return alert < startDate ? startDate : alert;
    }

    /// <summary>
    /// คำนวณวันครบกำหนดใหม่เมื่อวันเริ่มงานเปลี่ยน — ข้ามงานที่ HR ตั้งวันเอง (due_date_overridden)
    /// คืนรายการงานที่ถูกข้าม เพื่อแจ้งผู้ดูแลให้ตรวจวันที่แก้เอง
    /// </summary>
    public static IReadOnlyList<PlanTask> Reschedule(IEnumerable<PlanTask> tasks, DateOnly newStartDate)
    {
        var skipped = new List<PlanTask>();
        foreach (var t in tasks)
        {
            if (t.DueDateOverridden) { skipped.Add(t); continue; }
            t.DueDate = TaskDueDate(newStartDate, t.OffsetDays);
        }
        return skipped;
    }
}
