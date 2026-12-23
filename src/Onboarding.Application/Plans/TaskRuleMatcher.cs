using Onboarding.Domain.Entities;

namespace Onboarding.Application.Plans;

public sealed record TaskMatchResult(
    IReadOnlyList<TemplateTask> MatchedTasks,
    bool NeedsReview,
    IReadOnlyList<string> MissingFields);

/// <summary>
/// ตัดสินว่างานจาก template ใช้กับพนักงานคนนี้หรือไม่ (ตาราง template_task_rules · สเปกข้อ 10.1 และ T01/T02)
/// NULL = ไม่จำกัด · หลายช่องในแถวเดียวต้องตรงทุกช่อง (AND) · หลายแถวต้องตรงอย่างน้อยหนึ่งแถว (OR) · ไม่มีกฎ = ทุกคนได้
/// </summary>
public static class TaskRuleMatcher
{
    public static TaskMatchResult Evaluate(IEnumerable<TemplateTask> templateTasks, NewHire hire)
    {
        var missingFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var matched = new List<TemplateTask>();
        var seenTaskCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var task in templateTasks.OrderBy(t => t.SortOrder).ThenBy(t => t.Id))
        {
            if (task.Rules.Count == 0)
            {
                if (seenTaskCodes.Add(task.TaskCode))
                    matched.Add(task);
                continue;
            }

            // ตรวจว่าข้อมูลที่กฎต้องใช้ขาดหรือไม่ (สเปก T02: ขาดสถานที่ซึ่งจำเป็นต่อการเลือกงาน → needs_review)
            foreach (var rule in task.Rules)
            {
                if (!string.IsNullOrWhiteSpace(rule.Department) && string.IsNullOrWhiteSpace(hire.Department))
                    missingFields.Add("department");
                if (!string.IsNullOrWhiteSpace(rule.Position) && string.IsNullOrWhiteSpace(hire.Position))
                    missingFields.Add("position");
                if (!string.IsNullOrWhiteSpace(rule.WorkLocation) && string.IsNullOrWhiteSpace(hire.WorkLocation))
                    missingFields.Add("work_location");
            }

            if (task.Rules.Any(r => RuleMatches(r, hire)) && seenTaskCodes.Add(task.TaskCode))
                matched.Add(task);
        }

        return new TaskMatchResult(matched, missingFields.Count > 0, missingFields.Order().ToList());
    }

    private static bool RuleMatches(TemplateTaskRule rule, NewHire hire)
        => FieldMatches(rule.Department, hire.Department)
        && FieldMatches(rule.Position, hire.Position)
        && FieldMatches(rule.WorkLocation, hire.WorkLocation);

    private static bool FieldMatches(string? ruleValue, string? hireValue)
        => string.IsNullOrWhiteSpace(ruleValue)
        || (!string.IsNullOrWhiteSpace(hireValue) && string.Equals(ruleValue.Trim(), hireValue.Trim(), StringComparison.OrdinalIgnoreCase));
}
