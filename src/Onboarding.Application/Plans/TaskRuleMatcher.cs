namespace Onboarding.Application.Plans;

/// <summary>
/// ตัดสินว่างานจาก template ใช้กับพนักงานคนนี้หรือไม่ (ตาราง template_task_rules)
/// NULL = ไม่จำกัด · หลายช่องในแถวเดียวต้องตรงทุกช่อง · หลายแถวต้องตรงอย่างน้อยหนึ่งแถว · ไม่มีกฎ = ทุกคนได้
/// </summary>
public class TaskRuleMatcher
{
    // TODO: Matches(TemplateTask task, IEnumerable<TemplateTaskRule> rules, NewHire hire)
}
