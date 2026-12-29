using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Onboarding.IntegrationTests.Seed;

namespace Onboarding.IntegrationTests.Api;

public class DevBApiTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static HttpContent? NoBody => null;

    private static async Task ScheduleAsync(ApiFactory app, int taskId)
    {
        var it = app.As(ApiFactory.It);
        if ((await app.QueryAsync(db => db.PlanTasks.Where(t => t.Id == taskId).Select(t => t.Status).SingleAsync()))
            == Domain.Enums.PlanTaskStatus.Todo)
            Assert.Equal(200, await it.PostAsync($"/api/tasks/{taskId}/start", NoBody).StatusAsync());
        Assert.Equal(200, await it.PostAsJsonAsync($"/api/tasks/{taskId}/ready-for-pickup",
            new { appointmentAt = "2027-02-01T10:00:00+07:00", pickupLocation = "ห้อง IT ชั้น 4" }).StatusAsync());
    }

    private static MultipartFormDataContent Upload(int taskId, string name)
    {
        var file = new ByteArrayContent("%PDF-1.7 demo"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return new MultipartFormDataContent { { new StringContent(taskId.ToString(System.Globalization.CultureInfo.InvariantCulture)), "taskId" }, { file, "file", name } };
    }

    [Fact]
    public async Task Check_in_before_the_start_date_returns_a_409_problem()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        app.Time.AdjustTime(new DateTimeOffset(2027, 1, 31, 2, 0, 0, TimeSpan.Zero));
        var me = await app.SignInNewHireAsync();

        var response = await me.PostAsync("/api/me/check-in", NoBody);

        Assert.Equal(System.Net.HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("1 ก.พ. 2570", (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task T03_T04_handover_from_check_in_to_single_receipt()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var notebook = await app.TaskIdAsync("IT_NOTEBOOK");
        await ScheduleAsync(app, notebook);
        var me = await app.SignInNewHireAsync();

        Assert.Equal(409, await me.PostAsync($"/api/me/tasks/{notebook}/receive", NoBody).StatusAsync());
        Assert.Equal(200, await me.PostAsync("/api/me/check-in", NoBody).StatusAsync());
        Assert.Equal(200, await me.PostAsJsonAsync($"/api/me/tasks/{notebook}/report-issue", new { reason = "ขาดสายชาร์จ" }).StatusAsync());
        await ScheduleAsync(app, notebook);
        Assert.Equal(200, await me.PostAsync($"/api/me/tasks/{notebook}/receive", NoBody).StatusAsync());
        Assert.Equal(200, await me.PostAsync($"/api/me/tasks/{notebook}/receive", NoBody).StatusAsync());

        var plan = await me.GetAsync("/api/me/plan").ReadJsonAsync();
        var task = plan.GetProperty("tasks").EnumerateArray().Single(t => t.GetProperty("taskCode").GetString() == "IT_NOTEBOOK");
        Assert.Equal("received", task.GetProperty("status").GetString());
        Assert.Equal("handover", task.GetProperty("taskKind").GetString());
        Assert.Equal("first_day", task.GetProperty("stage").GetString());
        Assert.Equal("IT", task.GetProperty("assigneeTeamCode").GetString());
        Assert.Equal("2027-02-01T10:00:00+07:00", task.GetProperty("handover").GetProperty("appointmentAt").GetString());
        Assert.Single(task.GetProperty("history").EnumerateArray(), h => h.GetProperty("action").GetString() == "handover_received");
        Assert.Equal("สมชาย หัวหน้าทีม", plan.GetProperty("manager").GetProperty("name").GetString());
        Assert.Equal("08:30", plan.GetProperty("firstDayInfo").GetProperty("arrivalTime").GetString());
        Assert.Equal(1, await app.QueryAsync(db => db.Handovers.CountAsync()));
    }

    [Fact]
    public async Task Documents_upload_review_and_download()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var task = await app.TaskIdAsync("DOC_ID_CARD");
        var me = await app.SignInNewHireAsync();

        Assert.Equal(409, await me.PostAsync("/api/me/documents", Upload(task, "card.pdf")).StatusAsync());
        Assert.Equal(200, await me.PostAsync("/api/me/pdpa-accept", NoBody).StatusAsync());
        Assert.Equal(400, await me.PostAsync("/api/me/documents", Upload(task, "card.exe")).StatusAsync());
        var id = (await me.PostAsync("/api/me/documents", Upload(task, "card.pdf")).ReadJsonAsync()).GetProperty("id").GetInt32();

        var hr = app.As(ApiFactory.Hr);
        Assert.Equal(400, await hr.PostAsJsonAsync($"/api/documents/{id}/review", new { decision = "maybe" }).StatusAsync());
        Assert.Equal(204, await hr.PostAsJsonAsync($"/api/documents/{id}/review", new { decision = "approved" }).StatusAsync());
        Assert.StartsWith("https://storage.test/", (await me.GetAsync($"/api/documents/{id}/download-url").ReadJsonAsync()).GetProperty("url").GetString()!);
    }

    [Fact]
    public async Task T09_other_cases_are_refused_and_magic_link_session_is_limited()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var me = await app.SignInNewHireAsync();
        var otherTask = await app.TaskIdAsync("IT_NOTEBOOK", "DEMO-0002");

        Assert.Equal(401, await app.CreateClient().GetAsync("/api/me/plan").StatusAsync());
        Assert.Equal(401, await app.CreateClient().PostAsJsonAsync("/api/auth/magic-link/verify", new { token = "nope" }).StatusAsync());
        Assert.Equal(403, await me.PostAsync($"/api/me/tasks/{otherTask}/receive", NoBody).StatusAsync());
        Assert.Equal(403, await me.GetAsync("/api/hr/dashboard").StatusAsync());
        Assert.Equal(403, await me.GetAsync($"/api/plans/{await app.PlanIdAsync("DEMO-0002")}").StatusAsync());
        Assert.Equal(403, await app.As(ApiFactory.It).GetAsync("/api/hr/new-hires").StatusAsync());
    }

    [Fact]
    public async Task Cancelling_the_plan_ends_the_new_hire_session()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var me = await app.SignInNewHireAsync();
        var planId = await app.PlanIdAsync();

        Assert.Equal(204, await app.As(ApiFactory.Hr).PostAsJsonAsync($"/api/plans/{planId}/cancel", new { reason = "สละสิทธิ์" }).StatusAsync());
        Assert.Equal(401, await me.GetAsync("/api/me/plan").StatusAsync());
    }

    [Fact]
    public async Task Tasks_list_and_it_completes_the_account_task()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var it = app.As(ApiFactory.It);
        var sso = await app.TaskIdAsync("ACCOUNT_SSO");

        var list = await it.GetAsync("/api/tasks?scope=team&status=todo&dueBefore=2027-01-31").ReadJsonAsync();
        Assert.Contains(list.EnumerateArray(), t => t.GetProperty("id").GetInt32() == sso);
        Assert.Equal(400, await it.GetAsync("/api/tasks?scope=all").StatusAsync());
        Assert.Equal(400, await it.GetAsync("/api/tasks?status=unknown").StatusAsync());

        Assert.Equal(200, await it.PostAsync($"/api/tasks/{sso}/start", NoBody).StatusAsync());
        Assert.Equal(200, await it.PostAsJsonAsync($"/api/tasks/{sso}/complete", new { companyEmail = "palm@example.com" }).StatusAsync());
        var me = await app.As("palm@example.com").GetAsync("/api/auth/me").ReadJsonAsync();
        Assert.True(me.GetProperty("newHireId").GetInt32() > 0);
    }

    [Fact]
    public async Task Probation_submit_confirm_and_hr_views()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var planId = await app.PlanIdAsync();
        var criteria = new[] { "งาน", "ทีม", "วินัย", "เรียนรู้" }.Select(name => new { name, score = 4 });

        var evalId = (await app.As(ApiFactory.Manager)
            .PostAsJsonAsync($"/api/plans/{planId}/probation", new { criteria, result = "pass" }).ReadJsonAsync()).GetProperty("id").GetInt32();
        var hr = app.As(ApiFactory.Hr);
        var confirmed = await hr.PostAsync($"/api/plans/{planId}/probation/{evalId}/confirm", NoBody).ReadJsonAsync();
        Assert.Equal("disabled", confirmed.GetProperty("syncStatus").GetString());
        Assert.False(await app.QueryAsync(db => db.OutboxMessages.AnyAsync(m => m.Type == "manpower_probation_result")));

        var summary = await hr.GetAsync("/api/hr/dashboard").ReadJsonAsync();
        Assert.Equal(3, summary.GetProperty("totalNewHires").GetInt32());
        var list = await hr.GetAsync("/api/hr/new-hires").ReadJsonAsync();
        var first = list.EnumerateArray().First();
        Assert.Contains(first.GetProperty("readiness").GetString(), new[] { "ready", "preparing", "needs_attention" });
        var detail = await hr.GetAsync($"/api/hr/new-hires/{first.GetProperty("newHireId").GetInt32()}").ReadJsonAsync();
        Assert.Equal(JsonValueKind.Array, detail.GetProperty("history").ValueKind);
    }

    [Fact]
    public async Task Frontend_origin_is_allowed_and_cookie_writes_from_other_origins_are_refused()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/me/plan");
        preflight.Headers.Add("Origin", "http://localhost:3000");
        preflight.Headers.Add("Access-Control-Request-Method", "GET");
        var response = await app.CreateClient().SendAsync(preflight);
        Assert.Equal("http://localhost:3000", response.Headers.GetValues("Access-Control-Allow-Origin").Single());

        var me = await app.SignInNewHireAsync();
        me.DefaultRequestHeaders.Add("Origin", "https://evil.example");
        Assert.Equal(403, await me.PostAsync("/api/me/check-in", NoBody).StatusAsync());
    }

    [Fact]
    public async Task Dashboard_works_before_the_national_id_key_is_configured()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        await using var noKey = app.WithWebHostBuilder(b => b.UseSetting("Security:NationalIdKey", ""));
        var hr = noKey.CreateClient();
        hr.DefaultRequestHeaders.Add("X-Dev-User", ApiFactory.Hr);
        var newHireId = await app.QueryAsync(db => db.NewHires.Where(n => n.ManpowerEmployeeId == "DEMO-0001").Select(n => n.Id).SingleAsync());

        Assert.Equal(200, await hr.GetAsync("/api/hr/dashboard").StatusAsync());
        Assert.Equal(200, await hr.GetAsync("/api/hr/new-hires").StatusAsync());
        Assert.Equal(200, await hr.GetAsync($"/api/hr/new-hires/{newHireId}").StatusAsync());   // ไม่มีเลขบัตร = ไม่ต้องใช้กุญแจ
    }

    [Fact]
    public async Task OpenApi_document_lists_the_employee_endpoints()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var paths = (await app.CreateClient().GetAsync("/openapi/v1.json").ReadJsonAsync()).GetProperty("paths");

        foreach (var path in new[] { "/api/me/plan", "/api/me/documents", "/api/tasks/{id}/ready-for-pickup", "/api/hr/new-hires/{id}" })
            Assert.True(paths.TryGetProperty(path, out _), path);
    }
}
