using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Onboarding.Domain.Enums;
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
        var criteria = new[] { "งาน", "ทีม", "วินัย", "เรียนรู้" }.Select(name => new { name, score = 4 });
        var manager = app.As(ApiFactory.Manager);
        var id = (await manager.PostAsJsonAsync($"/api/plans/{planId}/probation", new { criteria, result = "pass" })
            .ReadJsonAsync()).GetProperty("id").GetInt32();
        var confirmed = await app.As(ApiFactory.Hr).PostAsync($"/api/plans/{planId}/probation/{id}/confirm", null).ReadJsonAsync();
        Assert.Equal("active", confirmed.GetProperty("planStatus").GetString());   // ยังมีงานบังคับค้าง

        Assert.Equal(409, await manager.PostAsJsonAsync($"/api/plans/{planId}/probation", new { criteria, result = "fail" }).StatusAsync());
    }

    private static object ManpowerEvent(string eventId, string type, string startDate, string department) => new
    {
        eventId,
        eventType = type,
        occurredAt = "2027-02-01T09:00:00+07:00",
        employee = new
        {
            manpowerEmployeeId = "EMP-RE", firstNameTh = "ก้อง", lastNameTh = "ทดสอบ", employmentType = "permanent",
            startDate, department, personalEmail = "kong.re@personal.test", scopeId = "HQ",
        },
    };

    private static async Task<HttpClient> ManpowerAsync(ApiFactory app, params (string Id, string Type, string Start, string Department)[] events)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", ApiFactory.InboundKey);
        foreach (var (id, type, start, department) in events)
            Assert.Equal(202, await client.PostAsJsonAsync("/api/integrations/manpower/events", ManpowerEvent(id, "new_hire." + type, start, department)).StatusAsync());
        return client;
    }

    private static Task<(DateOnly Start, string? Department, DateOnly Due)> OpenPlanAsync(ApiFactory app) => app.QueryAsync(async db =>
    {
        var row = await db.PlanTasks
            .Where(t => t.TaskCode == "DOC_ID_CARD" && t.Plan.NewHire.ManpowerEmployeeId == "EMP-RE"
                && t.Plan.Status != PlanStatus.Cancelled)
            .Select(t => new { t.Plan.NewHire.StartDate, t.Plan.NewHire.Department, t.DueDate })
            .SingleAsync();
        return (row.StartDate, row.Department, row.DueDate);
    });

    [Fact]
    public async Task Accepting_again_after_cancel_uses_the_new_employee_data()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);

        await ManpowerAsync(app,
            ("re-1", "accepted", "2027-03-01", "ฝ่ายบัญชี"),
            ("re-2", "cancelled", "2027-03-01", "ฝ่ายบัญชี"),
            ("re-3", "accepted", "2027-04-01", "ฝ่ายขาย"));

        Assert.Equal((new DateOnly(2027, 4, 1), "ฝ่ายขาย", new DateOnly(2027, 3, 18)), await OpenPlanAsync(app));
    }

    [Fact]
    public async Task Accepting_again_while_the_plan_is_open_changes_nothing()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);

        await ManpowerAsync(app,
            ("re-1", "accepted", "2027-03-01", "ฝ่ายบัญชี"),
            ("re-2", "accepted", "2027-04-01", "ฝ่ายขาย"));

        // วันเริ่มงานเปลี่ยนต้องมาทาง start_date_changed เท่านั้น
        Assert.Equal((new DateOnly(2027, 3, 1), "ฝ่ายบัญชี", new DateOnly(2027, 2, 15)), await OpenPlanAsync(app));
    }
}
