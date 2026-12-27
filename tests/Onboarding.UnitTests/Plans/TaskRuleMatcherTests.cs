using Onboarding.Application.Plans;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.UnitTests.Plans;

/// <summary>กรณีทดสอบ T01 และ T02 ตามสเปกข้อ 16.1</summary>
public class TaskRuleMatcherTests
{
    [Fact]
    public void T01_developer_at_site_gets_notebook_once_plus_ppe_and_safety()
    {
        var hire = new NewHire
        {
            ManpowerEmployeeId = "EMP-01",
            FirstNameTh = "ปาล์ม",
            LastNameTh = "ใจดี",
            EmploymentType = EmploymentType.Permanent,
            StartDate = new DateOnly(2027, 2, 1),
            Department = "IT",
            Position = "Frontend Developer",
            WorkLocation = "site",
        };

        var tasks = new List<TemplateTask>
        {
            new()
            {
                Id = 1, TaskCode = "NOTEBOOK", Title = "เตรียมโน้ตบุ๊ก", AssigneeType = AssigneeType.Team, AssigneeTeamId = 1, SortOrder = 1,
                Rules =
                [
                    new() { Position = "Frontend Developer" },
                    new() { Department = "IT", WorkLocation = "site" },
                ],
            },
            new()
            {
                Id = 2, TaskCode = "PPE", Title = "จัดชุด PPE", AssigneeType = AssigneeType.Team, AssigneeTeamId = 2, SortOrder = 2,
                Rules = [new() { WorkLocation = "site" }],
            },
            new()
            {
                Id = 3, TaskCode = "SAFETY_TRAINING", Title = "อบรมความปลอดภัย", AssigneeType = AssigneeType.Team, AssigneeTeamId = 3, SortOrder = 3,
                Rules = [new() { WorkLocation = "site" }],
            },
        };

        var result = TaskRuleMatcher.Evaluate(tasks, hire);

        Assert.False(result.NeedsReview);
        Assert.Equal(["NOTEBOOK", "PPE", "SAFETY_TRAINING"], result.MatchedTasks.Select(t => t.TaskCode));
    }

    [Fact]
    public void T02_missing_work_location_marks_plan_as_needs_review()
    {
        var hire = new NewHire
        {
            ManpowerEmployeeId = "EMP-02",
            FirstNameTh = "มะปราง",
            LastNameTh = "รักดี",
            EmploymentType = EmploymentType.Permanent,
            StartDate = new DateOnly(2027, 2, 1),
            WorkLocation = null,
        };

        var tasks = new List<TemplateTask>
        {
            new()
            {
                Id = 1, TaskCode = "PPE", Title = "จัดชุด PPE", AssigneeType = AssigneeType.Team, AssigneeTeamId = 2,
                Rules = [new() { WorkLocation = "site" }],
            },
        };

        var result = TaskRuleMatcher.Evaluate(tasks, hire);

        Assert.True(result.NeedsReview);
        Assert.Contains("work_location", result.MissingFields);
        Assert.Empty(result.MatchedTasks);
    }
}
