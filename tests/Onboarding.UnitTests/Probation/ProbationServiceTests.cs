using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Plans;
using Onboarding.Application.Probation;
using Onboarding.Domain.Common;
using Onboarding.Domain.Enums;
using Onboarding.UnitTests.DevB;

namespace Onboarding.UnitTests.Probation;

public class ProbationServiceTests
{
    private static readonly ProbationCriterion[] Four =
        [new("งาน", 4, null), new("ทีม", 4, null), new("วินัย", 5, null), new("เรียนรู้", 4, "ดี")];

    [Fact]
    public async Task Submit_withoutAScoreOnEveryCriterion_isRejected()
    {
        using var w = new World();
        ProbationCriterion[] missing = [.. Four[..3], new("หัวข้อที่สี่", null, null)];

        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            w.As(World.Manager).Probation.SubmitAsync(w.Plan.Id, missing, ProbationResult.Pass, null, null));

        Assert.Equal("criteria", error.Errors.Single().PropertyName);
        Assert.Empty(w.Db.ProbationEvaluations);
    }

    private static async Task<int> SubmitAsync(World w, ProbationResult result, int? extendDays = null)
        => (await w.As(World.Manager).Probation.SubmitAsync(w.Plan.Id, Four, result, extendDays, "ความเห็น")).Id;

    private static async Task FinishOtherTasksAsync(World w)
    {
        foreach (var task in w.Plan.Tasks.Where(t => t.Stage != OnboardingStage.Probation))
        {
            task.Status = task.RequiresHandover ? PlanTaskStatus.Received : PlanTaskStatus.Done;
        }
        await w.Db.SaveChangesAsync();
    }

    [Fact]
    public void T06_start_1_feb_2027_ends_30_may_and_alerts_23_may()
    {
        var due = DueDateCalculator.ProbationDueDate(World.Start, 119);
        Assert.Equal(new DateOnly(2027, 5, 30), due);
        Assert.Equal(new DateOnly(2027, 5, 23), DueDateCalculator.ProbationAlertDate(World.Start, due));
    }

    [Fact]
    public async Task Only_the_manager_submits_and_all_four_criteria_are_required()
    {
        using var w = new World();
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            w.As(World.Hr).Probation.SubmitAsync(w.Plan.Id, Four, ProbationResult.Pass, null, null));
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() =>
            w.As(World.Manager).Probation.SubmitAsync(w.Plan.Id, Four[..3], ProbationResult.Pass, null, null));

        await SubmitAsync(w, ProbationResult.Pass);
        await Assert.ThrowsAsync<ConflictException>(() => SubmitAsync(w, ProbationResult.Pass));
    }

    [Fact]
    public async Task T08_disabled_manpower_keeps_the_result_and_queues_nothing()
    {
        using var w = new World();
        await FinishOtherTasksAsync(w);
        var id = await SubmitAsync(w, ProbationResult.Pass);

        var result = await w.As(World.Hr).Probation.ConfirmAsync(w.Plan.Id, id);

        Assert.Equal(ProbationSyncStatus.Disabled, result.SyncStatus);
        Assert.Equal(PlanStatus.Completed, result.PlanStatus);
        Assert.False(await w.Db.OutboxMessages.AnyAsync());
    }

    [Fact]
    public async Task T08_enabled_manpower_queues_one_result_even_when_confirmed_twice()
    {
        using var w = new World { Manpower = { IsEnabled = true } };
        var id = await SubmitAsync(w, ProbationResult.Fail);

        await w.As(World.Hr).Probation.ConfirmAsync(w.Plan.Id, id);
        var again = await w.Probation.ConfirmAsync(w.Plan.Id, id);

        Assert.Equal(ProbationSyncStatus.Pending, again.SyncStatus);
        var message = await w.Db.OutboxMessages.SingleAsync();
        Assert.Contains("\"result\":\"failed\"", message.Payload);
        Assert.DoesNotContain("position", message.Payload, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Pass_does_not_close_the_plan_while_mandatory_tasks_are_open()
    {
        using var w = new World();
        var id = await SubmitAsync(w, ProbationResult.Pass);
        var result = await w.As(World.Hr).Probation.ConfirmAsync(w.Plan.Id, id);

        Assert.Equal(PlanStatus.Active, result.PlanStatus);
        Assert.Equal(["ACCOUNT_SSO", "DOC_ID_CARD", "IT_NOTEBOOK"], result.OpenMandatoryTasks.Order());
    }

    [Fact]
    public async Task Extend_moves_the_due_date_and_opens_the_next_round()
    {
        using var w = new World();
        var id = await SubmitAsync(w, ProbationResult.Extend, 30);
        await w.As(World.Hr).Probation.ConfirmAsync(w.Plan.Id, id);

        Assert.Equal(new DateOnly(2027, 6, 29), w.Plan.ProbationDueDate);
        Assert.Equal(new DateOnly(2027, 6, 29), w.Task("PROBATION_DUE").DueDate);
        await SubmitAsync(w, ProbationResult.Pass);
        Assert.Equal([1, 2], await w.Db.ProbationEvaluations.OrderBy(e => e.Round).Select(e => e.Round).ToListAsync());
    }
}
