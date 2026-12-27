using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.IntegrationTests.Seed;

public class DevSeedTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly (string, string) Enabled = ("Seed:DevData", "true");

    [Fact]
    public async Task Database_update_adds_no_demo_data_by_default()
    {
        await using var services = postgres.CreateServices();
        using var scope = services.CreateScope();
        var db = await scope.MigrateAsync();

        Assert.False(await db.NewHires.AnyAsync());
        Assert.False(await db.UserRoles.AnyAsync());
        Assert.False(await db.TeamMembers.AnyAsync());
    }

    [Fact]
    public async Task Demo_new_hires_get_an_active_plan_with_tasks_for_their_work_location()
    {
        await using var services = postgres.CreateServices("Development", Enabled);
        using var scope = services.CreateScope();
        await scope.MigrateAsync();
        var db = await scope.MigrateAsync();   // รันซ้ำต้องไม่เพิ่มแถวซ้ำ

        var plans = await db.OnboardingPlans.Include(p => p.NewHire).Include(p => p.Tasks)
            .OrderBy(p => p.NewHire.ManpowerEmployeeId).ToListAsync();

        Assert.Equal(["office", "site"], plans.Select(p => p.NewHire.WorkLocation!));
        Assert.All(plans, p =>
        {
            Assert.Equal(PlanStatus.Active, p.Status);
            Assert.Equal(new DateOnly(2027, 5, 30), p.ProbationDueDate);
            Assert.All(p.Tasks, t => Assert.Equal(p.NewHire.StartDate.AddDays(t.OffsetDays), t.DueDate));
        });
        Assert.Equal(23, plans[0].Tasks.Count);
        Assert.DoesNotContain(plans[0].Tasks, t => t.TaskCode is "PPE" or "SAFETY_TRAINING");
        Assert.Equal(25, plans[1].Tasks.Count);

        var notebook = plans[0].Tasks.Single(t => t.TaskCode == "IT_NOTEBOOK");
        Assert.True(notebook is { RequiresHandover: true, IsBlocking: true, IsMandatory: true, Status: PlanTaskStatus.Todo });
        Assert.NotNull(notebook.SourceTemplateTaskId);

        Assert.Equal(6, await db.TeamMembers.CountAsync());
        Assert.Equal(3, await db.UserRoles.CountAsync());
        Assert.Contains(await db.UserRoles.ToListAsync(), r => r.Role == Roles.Hr && r.ScopeId == "SITE-A");
        Assert.Equal(1, await db.FirstDayInfos.CountAsync());
    }

    [Theory]
    [InlineData("Staging")]
    [InlineData("Production")]
    public void Demo_data_is_refused_outside_development(string environment)
        => Assert.Throws<InvalidOperationException>(() => postgres.CreateServices(environment, Enabled));
}
