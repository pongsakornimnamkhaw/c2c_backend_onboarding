using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Onboarding.Application.Auditing;
using Onboarding.Application.Plans;
using Onboarding.Application.Security;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.UnitTests.Plans;

/// <summary>กรณีทดสอบ PlanGenerator, T05 (PlanTaskEditor), T07 (PlanRescheduler), T10 (PlanCancellation)</summary>
public class PlanLifecycleTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 20, 9, 0, 0, TimeSpan.FromHours(7));

    [Fact]
    public async Task T05_manager_cannot_delete_mandatory_task_but_can_edit_optional_task()
    {
        using var scope = new TestDbScope();
        var db = scope.Db;
        var time = new FakeTimeProvider(Now);
        var managerUser = new FakeCurrentUser("manager@company.com");
        var auth = new ScopeAuthorizer(db, managerUser);
        var audit = new AuditTrail(db, managerUser, time);
        var editor = new PlanTaskEditor(db, auth, audit);

        var team = new Team { Code = "IT", Name = "ฝ่ายไอที" };
        db.Teams.Add(team);
        var hire = new NewHire { ManpowerEmployeeId = "EMP-T05", FirstNameTh = "ปาล์ม", LastNameTh = "ใจดี", EmploymentType = EmploymentType.Permanent, StartDate = new DateOnly(2027, 2, 1) };
        db.NewHires.Add(hire);
        await db.SaveChangesAsync();

        var plan = new OnboardingPlan
        {
            NewHireId = hire.Id,
            Status = PlanStatus.Active,
            ScopeId = "HQ",
            ManagerEmail = "manager@company.com",
            Tasks =
            [
                new() { TaskCode = "SAFETY", Title = "อบรมบังคับ", AssigneeType = AssigneeType.Team, AssigneeTeamId = team.Id, DueDate = new DateOnly(2027, 2, 1), IsMandatory = true, AllowManagerEdit = false },
                new() { TaskCode = "INTRO", Title = "แนะนำทีม", AssigneeType = AssigneeType.Manager, DueDate = new DateOnly(2027, 2, 3), IsMandatory = false, AllowManagerEdit = true },
            ],
        };
        db.OnboardingPlans.Add(plan);
        await db.SaveChangesAsync();

        var mandatory = plan.Tasks.Single(t => t.TaskCode == "SAFETY");
        var optional = plan.Tasks.Single(t => t.TaskCode == "INTRO");

        await Assert.ThrowsAsync<ForbiddenException>(() => editor.DeleteTaskAsync(plan.Id, mandatory.Id, "ลองลบ"));

        var updated = await editor.UpdateTaskAsync(plan.Id, optional.Id, new UpdatePlanTaskRequest(
            Title: "แนะนำทีม Frontend", Description: null, DueDate: new DateOnly(2027, 2, 5),
            AssigneeType: null, AssigneeTeamId: null, AssigneeEmail: null, Reason: "ปรับตามตารางทีม"));

        Assert.Equal("แนะนำทีม Frontend", updated.Title);
        Assert.Equal(new DateOnly(2027, 2, 5), updated.DueDate);
        Assert.True(updated.DueDateOverridden);
        Assert.Contains(db.AuditLogs, a => a.Action == "plan_task_updated");
    }

    [Fact]
    public async Task T07_reschedule_moves_probation_respects_override_and_resets_pickup()
    {
        using var scope = new TestDbScope();
        var db = scope.Db;
        var time = new FakeTimeProvider(Now);
        var user = new FakeCurrentUser("hr@company.com");
        var rescheduler = new PlanRescheduler(db, new AuditTrail(db, user, time));

        var team = new Team { Code = "IT", Name = "ฝ่ายไอที" };
        db.Teams.Add(team);
        var hire = new NewHire { ManpowerEmployeeId = "EMP-T07", FirstNameTh = "ปาล์ม", LastNameTh = "ใจดี", EmploymentType = EmploymentType.Permanent, StartDate = new DateOnly(2027, 2, 1) };
        db.NewHires.Add(hire);
        await db.SaveChangesAsync();

        var notebookTask = new PlanTask
        {
            TaskCode = "NOTEBOOK", Title = "รับโน้ตบุ๊ก", AssigneeType = AssigneeType.Team, AssigneeTeamId = team.Id,
            OffsetDays = -3, DueDate = new DateOnly(2027, 1, 29), RequiresHandover = true,
        };
        notebookTask.Start();
        notebookTask.MarkReadyForPickup();
        notebookTask.Handover = new Handover { AppointmentAt = Now.AddDays(10), PickupLocation = "ชั้น 4" };

        var overriddenTask = new PlanTask
        {
            TaskCode = "DOC", Title = "ตรวจเอกสาร", AssigneeType = AssigneeType.Team, AssigneeTeamId = team.Id,
            OffsetDays = -1, DueDate = new DateOnly(2027, 1, 30), DueDateOverridden = true,
        };

        var plan = new OnboardingPlan
        {
            NewHireId = hire.Id,
            Status = PlanStatus.Active,
            ProbationDays = 119,
            ProbationDueDate = new DateOnly(2027, 5, 30),
            Tasks = [notebookTask, overriddenTask],
        };
        db.OnboardingPlans.Add(plan);
        await db.SaveChangesAsync();

        var result = await rescheduler.RescheduleAsync(hire.Id, new DateOnly(2027, 2, 2));

        Assert.Equal(new DateOnly(2027, 5, 31), result.NewProbationDueDate);
        Assert.Equal(new DateOnly(2027, 1, 30), notebookTask.DueDate);
        Assert.Equal(PlanTaskStatus.InProgress, notebookTask.Status);
        Assert.Null(notebookTask.Handover.AppointmentAt);
        Assert.Equal(new DateOnly(2027, 1, 30), overriddenTask.DueDate);
        Assert.Single(result.SkippedOverriddenTaskIds, overriddenTask.Id);
    }

    [Fact]
    public async Task T10_cancel_plan_skips_mandatory_tasks_and_revokes_magic_links()
    {
        using var scope = new TestDbScope();
        var db = scope.Db;
        var time = new FakeTimeProvider(Now);
        var user = new FakeCurrentUser("hr@company.com");
        var cancellation = new PlanCancellation(db, time, new AuditTrail(db, user, time));

        var team = new Team { Code = "IT", Name = "ฝ่ายไอที" };
        db.Teams.Add(team);
        var hire = new NewHire { ManpowerEmployeeId = "EMP-T10", FirstNameTh = "ปาล์ม", LastNameTh = "ใจดี", EmploymentType = EmploymentType.Permanent, StartDate = new DateOnly(2027, 2, 1) };
        db.NewHires.Add(hire);
        await db.SaveChangesAsync();

        var plan = new OnboardingPlan
        {
            NewHireId = hire.Id,
            Status = PlanStatus.Active,
            Tasks =
            [
                new() { TaskCode = "MANDATORY", Title = "งานบังคับ", AssigneeType = AssigneeType.Team, AssigneeTeamId = team.Id, DueDate = new DateOnly(2027, 2, 1), IsMandatory = true },
            ],
        };
        db.OnboardingPlans.Add(plan);
        db.MagicLinkTokens.Add(new MagicLinkToken { NewHireId = hire.Id, TokenHash = "hash-1", ExpiresAt = Now.AddMinutes(15) });
        await db.SaveChangesAsync();

        await cancellation.CancelAsync(plan.Id, "ผู้สมัครสละสิทธิ์");

        Assert.Equal(PlanStatus.Cancelled, plan.Status);
        Assert.All(plan.Tasks, t => Assert.Equal(PlanTaskStatus.Skipped, t.Status));
        var token = await db.MagicLinkTokens.SingleAsync();
        Assert.Equal(Now, token.ExpiresAt);
    }
}
