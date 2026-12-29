using System.Net.Http.Json;
using System.Text;
using Onboarding.IntegrationTests.Seed;

namespace Onboarding.IntegrationTests.Api;

/// <summary>Integration regression tests บน PostgreSQL จริงสำหรับบั๊กทั้ง 7 จุดในระบบ Core + BE-B</summary>
public class BackendBugfixApiTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static StringContent Json(string raw) => new(raw, Encoding.UTF8, "application/json");

    [Fact]
    public async Task Plans_endpoints_require_sign_in_and_do_not_leak_plan_existence()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var planId = await app.PlanIdAsync();
        var anon = app.CreateClient();
        var outsider = app.As(ApiFactory.It);

        var addTaskJson = """{"taskCode":"X1","title":"งานเสริม","stage":"first_day","assigneeType":"manager","dueDate":"2027-02-10","isMandatory":false,"isBlocking":false,"allowManagerEdit":true,"requiresHandover":false,"requiresUpload":false}""";

        // ยังไม่ล็อกอิน: ทั้ง id ที่มีอยู่จริงและ id ที่ไม่มีต้องได้ 401 เท่ากัน
        foreach (var id in new[] { planId, 999999 })
        {
            Assert.Equal(401, await anon.GetAsync($"/api/plans/{id}").StatusAsync());
            Assert.Equal(401, await anon.PatchAsync($"/api/plans/{id}", Json("""{"buddyName":"x"}""")).StatusAsync());
            Assert.Equal(401, await anon.PostAsync($"/api/plans/{id}/cancel", Json("""{"reason":"x"}""")).StatusAsync());
            Assert.Equal(401, await anon.PostAsync($"/api/plans/{id}/regenerate", null).StatusAsync());
            Assert.Equal(401, await anon.PostAsync($"/api/plans/{id}/tasks", Json(addTaskJson)).StatusAsync());
        }

        // ล็อกอินแล้วแต่ไม่มีสิทธิ์ (IT): ทั้ง id ที่มีและไม่มีต้องได้ 403 เท่ากัน (ไม่เปิดเผย 404)
        foreach (var id in new[] { planId, 999999 })
        {
            Assert.Equal(403, await outsider.PatchAsync($"/api/plans/{id}", Json("""{"buddyName":"x"}""")).StatusAsync());
            Assert.Equal(403, await outsider.PostAsync($"/api/plans/{id}/cancel", Json("""{"reason":"x"}""")).StatusAsync());
            Assert.Equal(403, await outsider.PostAsync($"/api/plans/{id}/regenerate", null).StatusAsync());
            Assert.Equal(403, await outsider.PostAsync($"/api/plans/{id}/tasks", Json(addTaskJson)).StatusAsync());
        }
    }

    [Fact]
    public async Task Hr_query_enums_reject_numeric_and_unknown_values_with_400()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var hr = app.As(ApiFactory.Hr);

        Assert.Equal(200, await hr.GetAsync("/api/hr/outbox?status=pending").StatusAsync());
        Assert.Equal(400, await hr.GetAsync("/api/hr/outbox?status=99").StatusAsync());
        Assert.Equal(400, await hr.GetAsync("/api/hr/outbox?status=bogus").StatusAsync());

        Assert.Equal(200, await hr.GetAsync("/api/hr/templates?employmentType=permanent").StatusAsync());
        Assert.Equal(400, await hr.GetAsync("/api/hr/templates?employmentType=99").StatusAsync());
        Assert.Equal(400, await hr.GetAsync("/api/hr/templates?employmentType=bogus").StatusAsync());

        Assert.Equal(200, await hr.GetAsync("/api/hr/benefits?employmentType=permanent").StatusAsync());
        Assert.Equal(400, await hr.GetAsync("/api/hr/benefits?employmentType=99").StatusAsync());
    }

    [Fact]
    public async Task Null_and_blank_payloads_return_400_instead_of_500_or_201()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var hr = app.As(ApiFactory.Hr);
        var planId = await app.PlanIdAsync();

        Assert.Equal(400, await hr.PostAsync("/api/hr/teams", Json("""{"code":"   ","name":"   "}""")).StatusAsync());
        Assert.Equal(400, await hr.PostAsync("/api/hr/teams", Json("""{"code":null,"name":null}""")).StatusAsync());
        Assert.Equal(400, await hr.PostAsync("/api/hr/benefits", Json("""{"name":null,"employmentType":"permanent","eligibleAfterDays":0}""")).StatusAsync());
        Assert.Equal(400, await hr.PostAsync("/api/hr/roles", Json("""{"employeeEmail":null,"role":null,"scopeId":null}""")).StatusAsync());
        Assert.Equal(400, await hr.PostAsync($"/api/plans/{planId}/tasks", Json(
            """{"taskCode":null,"title":null,"stage":"first_day","assigneeType":"manager","dueDate":"2027-02-10","isMandatory":false,"isBlocking":false,"allowManagerEdit":true,"requiresHandover":false,"requiresUpload":false}""")).StatusAsync());

        var manpower = app.CreateClient();
        manpower.DefaultRequestHeaders.Add("X-Api-Key", ApiFactory.InboundKey);
        Assert.Equal(400, await manpower.PostAsync("/api/integrations/manpower/events",
            Json("""{"eventId":"bad-null","eventType":"new_hire.accepted","occurredAt":"2027-01-18T09:00:00+07:00","employee":null}""")).StatusAsync());
    }

    [Fact]
    public async Task Probation_endpoint_rejects_scores_outside_1_to_5_with_400()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var planId = await app.PlanIdAsync();
        var manager = app.As(ApiFactory.Manager);

        var bad = new
        {
            criteria = new[]
            {
                new { name = "งาน", score = 999 },
                new { name = "ทีม", score = -5 },
                new { name = "วินัย", score = 0 },
                new { name = "เรียนรู้", score = 4 },
            },
            result = "pass",
        };
        Assert.Equal(400, await manager.PostAsJsonAsync($"/api/plans/{planId}/probation", bad).StatusAsync());
    }
}
