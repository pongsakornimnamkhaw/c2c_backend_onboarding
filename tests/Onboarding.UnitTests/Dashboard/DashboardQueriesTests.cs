using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;
using Onboarding.UnitTests.DevB;

namespace Onboarding.UnitTests.Dashboard;

public class DashboardQueriesTests
{
    [Fact]
    public async Task Hr_sees_only_own_scope_and_readiness_is_separate_from_receipt()
    {
        using var w = new World(World.At(2027, 1, 20));
        w.Db.OnboardingPlans.Add(new OnboardingPlan
        {
            NewHire = new NewHire { ManpowerEmployeeId = "EMP-2", FirstNameTh = "แบงค์", LastNameTh = "ตั้งใจ", StartDate = World.Start },
            Status = PlanStatus.Active,
            ScopeId = "SITE-A",
        });
        w.Task("DOC_ID_CARD").Status = PlanTaskStatus.Done;
        w.Task("ACCOUNT_SSO").Status = PlanTaskStatus.Done;
        w.Task("IT_NOTEBOOK").Status = PlanTaskStatus.ReadyForPickup;
        await w.Db.SaveChangesAsync();

        var list = await w.As(World.Hr).Dashboard.GetNewHiresAsync();
        Assert.Equal("ready", list.Single().Readiness);

        var summary = await w.Dashboard.GetSummaryAsync();
        Assert.Equal((1, 1, 1, 0), (summary.TotalNewHires, summary.Ready, summary.ReadyForPickup, summary.Received));
    }

    [Fact]
    public async Task Overdue_work_needs_attention_and_is_grouped_by_team()
    {
        using var w = new World();
        var summary = await w.As(World.Hr).Dashboard.GetSummaryAsync();
        Assert.Equal(1, summary.NeedsAttention);
        Assert.Contains(summary.OverdueByTeam, t => t is { Team: "IT", Count: 2 });
    }

    [Fact]
    public async Task Non_hr_is_refused()
    {
        using var w = new World().As(World.It);
        await Assert.ThrowsAsync<ForbiddenException>(() => w.Dashboard.GetSummaryAsync());
        await Assert.ThrowsAsync<ForbiddenException>(() => w.Dashboard.GetNewHireAsync(w.Hire.Id));
    }

    [Fact]
    public async Task Detail_shows_the_national_id_to_hr_and_records_the_view()
    {
        using var w = new World();
        w.Hire.NationalIdEncrypted = "enc:1234567890123";
        await w.Db.SaveChangesAsync();

        var detail = await w.As(World.Hr).Dashboard.GetNewHireAsync(w.Hire.Id);

        Assert.Equal("1234567890123", detail.NationalId);
        var view = w.Db.AuditLogs.Single(a => a.Action == "national_id_viewed");
        Assert.DoesNotContain("1234567890123", $"{view.Before}{view.After}");
    }
}
