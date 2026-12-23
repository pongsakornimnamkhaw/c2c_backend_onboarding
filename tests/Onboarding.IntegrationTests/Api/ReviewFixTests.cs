using System.Net.Http.Json;
using Onboarding.IntegrationTests.Seed;

namespace Onboarding.IntegrationTests.Api;

public class ReviewFixTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly string[] MasterDataLists =
        ["/api/hr/teams", "/api/hr/roles", "/api/hr/templates", "/api/hr/benefits", "/api/hr/first-day-info"];

    [Fact]
    public async Task Master_data_lists_are_not_public()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);

        foreach (var url in MasterDataLists)
        {
            Assert.Equal((url, 403), (url, await app.CreateClient().GetAsync(url).StatusAsync()));
            Assert.Equal((url, 403), (url, await app.As(ApiFactory.It).GetAsync(url).StatusAsync()));
        }
    }

    [Fact]
    public async Task Hr_can_read_teams_and_templates()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var hr = app.As(ApiFactory.Hr);

        foreach (var url in new[] { "/api/hr/teams", "/api/hr/templates", "/api/hr/benefits", "/api/hr/first-day-info" })
            Assert.Equal((url, 200), (url, await hr.GetAsync(url).StatusAsync()));
    }

    [Fact]
    public async Task A_confirmed_final_probation_result_cannot_be_replaced()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var planId = await app.PlanIdAsync();
        var criteria = new[] { "งาน", "ทีม", "วินัย", "เรียนรู้" }.Select(name => new { name });
        var manager = app.As(ApiFactory.Manager);
        var id = (await manager.PostAsJsonAsync($"/api/plans/{planId}/probation", new { criteria, result = "pass" })
            .ReadJsonAsync()).GetProperty("id").GetInt32();
        var confirmed = await app.As(ApiFactory.Hr).PostAsync($"/api/plans/{planId}/probation/{id}/confirm", null).ReadJsonAsync();
        Assert.Equal("active", confirmed.GetProperty("planStatus").GetString());   // ยังมีงานบังคับค้าง

        Assert.Equal(409, await manager.PostAsJsonAsync($"/api/plans/{planId}/probation", new { criteria, result = "fail" }).StatusAsync());
    }
}
