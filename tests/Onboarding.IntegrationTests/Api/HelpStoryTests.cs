using System.Net.Http.Json;
using System.Text.Json;
using Onboarding.Application.Outbox;
using Onboarding.Domain.Entities;
using Onboarding.IntegrationTests.Seed;

namespace Onboarding.IntegrationTests.Api;

/// <summary>เรื่องเดโมที่ 1 ของ TEAM_PLAN ข้อ 6 (ติดตรงไหน ใครช่วย) ผ่าน API จริงบน PostgreSQL</summary>
public class HelpStoryTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Blocked_account_is_explained_by_the_bot_and_followed_up_until_resolved()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var it = app.As(ApiFactory.It);
        var hr = app.As(ApiFactory.Hr);
        var taskId = await app.TaskIdAsync("ACCOUNT_SSO");
        var itTeamId = await app.QueryAsync(db => Task.FromResult(db.Teams.Single(t => t.Code == "IT").Id));
        await it.PostAsJsonAsync($"/api/tasks/{taskId}/block", new { reason = "รอชื่อจาก HR", waitingOnTeamCode = "HR" }).ReadJsonAsync();
        Assert.Equal(201, await hr.PostAsJsonAsync("/api/hr/faqs",
            new { question = "เข้าอีเมลไม่ได้", answer = "ลองรีเซ็ตรหัสผ่านก่อน", keywords = "อีเมล", teamId = itTeamId }).StatusAsync());

        var me = await app.SignInNewHireAsync();
        var answer = await me.PostAsJsonAsync("/api/me/assistant/ask", new { question = "เข้าอีเมลไม่ได้" }).ReadJsonAsync();
        var text = answer.GetProperty("text").GetString();
        Assert.Contains("ลองรีเซ็ตรหัสผ่านก่อน", text);
        Assert.Contains("ติดปัญหา: รอชื่อจาก HR", text);
        Assert.Contains("รอฝ่ายทรัพยากรบุคคล", text);
        Assert.Equal(itTeamId, answer.GetProperty("suggestedTeamId").GetInt32());

        var created = await me.PostAsJsonAsync("/api/me/support-requests",
            new { teamId = itTeamId, topic = "เข้าอีเมลไม่ได้", detail = "ขึ้นรหัสผ่านไม่ถูกต้อง" }).ReadJsonAsync();
        var id = created.GetProperty("id").GetInt32();

        Assert.Single((await it.GetAsync("/api/support-requests?status=open").ReadJsonAsync()).EnumerateArray());
        Assert.Equal(200, await it.PostAsync($"/api/support-requests/{id}/start", null).StatusAsync());
        Assert.Single((await it.GetAsync("/api/support-requests?status=in_progress").ReadJsonAsync()).EnumerateArray());
        Assert.Equal(400, await it.GetAsync("/api/support-requests?status=closed").StatusAsync());
        Assert.Equal(400, await it.GetAsync("/api/support-requests?status=2").StatusAsync());
        Assert.Equal(200, await it.PostAsJsonAsync($"/api/support-requests/{id}/resolve", new { note = "รีเซ็ตให้แล้ว" }).StatusAsync());
        Assert.Equal("resolved", (await me.GetAsync("/api/me/support-requests").ReadJsonAsync())[0].GetProperty("status").GetString());

        // อีเมลแจ้งฝ่ายและแจ้งพนักงานต้องเป็นชนิดที่ OutboxDispatcher ส่งได้
        var outbox = await app.QueryAsync(db => Task.FromResult(db.OutboxMessages.Select(m => new { m.Type, m.Payload }).ToList()));
        Assert.All(outbox, m => Assert.Contains(m.Type, new[] { OutboxTypes.Email, OutboxTypes.ManpowerProbationResult }));
        var recipients = outbox.Where(m => m.Type == OutboxTypes.Email)
            .Select(m => JsonSerializer.Deserialize<EmailOutboxPayload>(m.Payload, JsonSerializerOptions.Web)!)
            .Where(m => m.Subject.Contains("ขอความช่วยเหลือ", StringComparison.Ordinal))
            .Select(m => m.To)
            .ToList();
        Assert.Contains(ApiFactory.It, recipients);
        Assert.Contains(ApiFactory.NewHire, recipients);
    }

    [Fact]
    public async Task Pulse_is_accepted_once_per_known_moment_and_hidden_from_the_manager()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        var me = await app.SignInNewHireAsync();

        Assert.Equal(201, await me.PostAsJsonAsync("/api/me/pulse", new { moment = "day1", mood = 4, wantsContact = false }).StatusAsync());
        Assert.Equal(400, await me.PostAsJsonAsync("/api/me/pulse", new { moment = 99, mood = 4, wantsContact = false }).StatusAsync());
        Assert.Single((await app.As(ApiFactory.Hr).GetAsync("/api/hr/pulse?moment=day1").ReadJsonAsync()).EnumerateArray());
        Assert.Equal(400, await app.As(ApiFactory.Hr).GetAsync("/api/hr/pulse?moment=day2").StatusAsync());
        Assert.Equal(403, await app.As(ApiFactory.Manager).GetAsync("/api/hr/pulse").StatusAsync());
    }
}
