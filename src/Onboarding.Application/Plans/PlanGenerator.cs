namespace Onboarding.Application.Plans;

/// <summary>
/// สร้างแผนรายคนจาก template (สเปกหัวข้อ 10.1): เลือก template ที่ active ตาม employment_type →
/// เลือกงานด้วย <see cref="TaskRuleMatcher"/> → snapshot เป็น plan_tasks พร้อมคำนวณ due_date
/// </summary>
public class PlanGenerator
{
    // TODO: GenerateAsync(NewHire) — needs_template / needs_review เมื่อไม่มี template หรือข้อมูลขาด
    public Task GenerateAsync(int newHireId, CancellationToken ct = default)
        => throw new NotImplementedException();
}
