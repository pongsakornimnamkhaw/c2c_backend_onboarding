using System.Net.Http.Json;
using System.Text.Json;
using Onboarding.IntegrationTests.Seed;

namespace Onboarding.IntegrationTests.Api;

/// <summary>เรื่องเดโมของ TEAM_PLAN ข้อ 6 ในส่วนของ BE-B ผ่าน API จริงบน PostgreSQL</summary>
public class DemoStoryTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Reviewed = "DEMO-0003";

    private static object[] Criteria(int score) =>
        [.. new[] { "คุณภาพของงาน", "การเรียนรู้และปรับตัว", "การทำงานร่วมกับทีม", "ความรับผิดชอบและวินัย" }
            .Select(name => new { name, score, evidence = "ตัวอย่างงาน" })];

    [Fact]
    public async Task Blocked_task_is_visible_on_every_api_that_returns_tasks()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var it = app.As(ApiFactory.It);
        var hr = app.As(ApiFactory.Hr);
        var taskId = await app.TaskIdAsync("ACCOUNT_SSO");
        var planId = await app.PlanIdAsync();
        var newHireId = await app.QueryAsync(db => Task.FromResult(db.OnboardingPlans.Where(p => p.Id == planId).Select(p => p.NewHireId).Single()));

        var blocked = await it.PostAsJsonAsync($"/api/tasks/{taskId}/block", new { reason = "รอชื่อจาก HR", waitingOnTeamCode = "HR" }).ReadJsonAsync();
        Assert.Equal("ฝ่ายทรัพยากรบุคคล", blocked.GetProperty("blocked").GetProperty("waitingOnTeamName").GetString());

        var views = new[]
        {
            Find(await it.GetAsync("/api/tasks?scope=team").ReadJsonAsync(), taskId),
            Find((await app.As(ApiFactory.NewHire).GetAsync("/api/me/plan").ReadJsonAsync()).GetProperty("tasks"), taskId),
            Find((await hr.GetAsync($"/api/plans/{planId}").ReadJsonAsync()).GetProperty("tasks"), taskId),
            Find((await hr.GetAsync($"/api/hr/new-hires/{newHireId}").ReadJsonAsync()).GetProperty("summary").GetProperty("tasks"), taskId),
        };
        Assert.All(views, task =>
        {
            Assert.Equal("รอชื่อจาก HR", task.GetProperty("blocked").GetProperty("reason").GetString());
            Assert.Equal("สมพงษ์ รักดี", task.GetProperty("contact").GetProperty("name").GetString());
        });

        var listed = (await hr.GetAsync("/api/hr/new-hires").ReadJsonAsync()).EnumerateArray()
            .Single(h => h.GetProperty("planId").GetInt32() == planId);
        Assert.Equal("needs_attention", listed.GetProperty("readiness").GetString());

        var cleared = await it.PostAsync($"/api/tasks/{taskId}/unblock", null).ReadJsonAsync();
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("blocked").ValueKind);
    }

    [Fact]
    public async Task New_hire_with_a_magic_link_can_block_only_their_own_task()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var me = await app.SignInNewHireAsync();
        var own = await app.TaskIdAsync("TRAINING_WEEK_1");

        Assert.Equal(200, await me.PostAsJsonAsync($"/api/tasks/{own}/block", new { reason = "ยังไม่มีบัญชีเข้าอบรม", waitingOnTeamCode = "IT" }).StatusAsync());
        Assert.Equal(200, await me.PostAsync($"/api/tasks/{own}/unblock", null).StatusAsync());
        Assert.Equal(403, await me.PostAsJsonAsync($"/api/tasks/{await app.TaskIdAsync("ACCOUNT_SSO")}/block", new { reason = "x" }).StatusAsync());
        Assert.Equal(403, await me.GetAsync($"/api/plans/{await app.PlanIdAsync()}/progress").StatusAsync());
        Assert.Equal(200, await me.GetAsync("/api/me/progress-reviews").StatusAsync());
    }

    [Fact]
    public async Task Growth_story_from_two_reviewed_rounds_to_a_confirmed_result()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var planId = await app.PlanIdAsync(Reviewed);
        var manager = app.As(ApiFactory.Manager);
        var hr = app.As(ApiFactory.Hr);
        var employee = app.As("fah@example.com");

        // 1–2: เห็นรอบ 45 และ 90 ของหัวหน้าและของตัวเอง
        var progress = await manager.GetAsync($"/api/plans/{planId}/progress").ReadJsonAsync();
        Assert.Equal(["day45:manager", "day45:self", "day90:manager", "day90:self"],
            progress.EnumerateArray().Select(Key).Order(StringComparer.Ordinal));
        Assert.Contains(progress.EnumerateArray(), r => r.GetProperty("focus").GetArrayLength() > 0);

        // พนักงานประเมินตัวเองรอบสุดท้ายก่อน หัวหน้ายังไม่เห็นจนกว่าจะส่งของตัวเอง
        Assert.Equal(201, await employee.PostAsJsonAsync("/api/me/progress-reviews", new { checkpoint = "final", criteria = Criteria(4) }).StatusAsync());
        Assert.Equal(409, await employee.PostAsJsonAsync("/api/me/progress-reviews", new { checkpoint = "final", criteria = Criteria(4) }).StatusAsync());
        Assert.Equal(400, await employee.PostAsJsonAsync("/api/me/progress-reviews", new { checkpoint = "day30", criteria = Criteria(4) }).StatusAsync());
        Assert.DoesNotContain((await manager.GetAsync($"/api/plans/{planId}/progress").ReadJsonAsync()).EnumerateArray(), r => Key(r) == "final:self");
        Assert.Equal(409, await manager.PostAsJsonAsync($"/api/plans/{planId}/progress-reviews", new { checkpoint = "day90", criteria = Criteria(5) }).StatusAsync());

        // 3: หัวหน้าประเมินรอบสุดท้าย (คะแนนไม่ครบบันทึกไม่ได้)
        var noScore = new[] { "งาน", "ทีม", "วินัย", "เรียนรู้" }.Select(name => new { name });
        Assert.Equal(400, await manager.PostAsJsonAsync($"/api/plans/{planId}/probation", new { criteria = noScore, result = "pass" }).StatusAsync());
        var evaluation = (await manager.PostAsJsonAsync($"/api/plans/{planId}/probation", new { criteria = Criteria(5), result = "pass" })
            .ReadJsonAsync()).GetProperty("id").GetInt32();
        var after = await manager.GetAsync($"/api/plans/{planId}/progress").ReadJsonAsync();
        Assert.Contains(after.EnumerateArray(), r => Key(r) == "final:self");
        Assert.Contains(after.EnumerateArray(), r => Key(r) == "final:manager");

        // 4: HR ยืนยันผล
        Assert.Equal(200, await hr.PostAsync($"/api/plans/{planId}/probation/{evaluation}/confirm", null).StatusAsync());
        Assert.Equal(6, (await hr.GetAsync($"/api/plans/{planId}/progress").ReadJsonAsync()).GetArrayLength());
    }

    private static string Key(JsonElement r) => $"{r.GetProperty("checkpoint").GetString()}:{r.GetProperty("reviewer").GetString()}";

    private static JsonElement Find(JsonElement tasks, int id) => tasks.EnumerateArray().Single(t => t.GetProperty("id").GetInt32() == id);
}
