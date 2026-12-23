using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Outbox;
using Onboarding.Domain.Enums;
using Onboarding.UnitTests.DevB;

namespace Onboarding.UnitTests.Notifications;

public class NotificationServiceTests
{
    private static async Task<List<EmailOutboxPayload>> RunAsync(World w, DateOnly today)
    {
        var before = await w.Db.OutboxMessages.Select(m => m.Id).ToListAsync();
        await w.Notifications.QueueDailyAsync(today);
        var all = await w.Db.OutboxMessages.ToListAsync();
        return [.. all.Where(m => !before.Contains(m.Id))
            .Select(m => JsonSerializer.Deserialize<EmailOutboxPayload>(m.Payload, JsonSerializerOptions.Web)!)];
    }

    [Fact]
    public async Task Welcome_is_sent_at_d14_only_once()
    {
        using var w = new World();
        var sent = await RunAsync(w, World.Start.AddDays(-14));
        Assert.Contains(sent, m => m.To == World.HireEmail && m.Subject.Contains("ยินดีต้อนรับ"));
        Assert.Empty(await RunAsync(w, World.Start.AddDays(-14)));
    }

    [Fact]
    public async Task Late_data_gets_one_summary_and_alerts_hr()
    {
        using var w = new World();
        var sent = await RunAsync(w, World.Start.AddDays(-5));
        Assert.Single(sent, m => m.To == World.HireEmail && m.Subject.Contains("สรุป"));
        Assert.Contains(sent, m => m.To == World.Hr);
        Assert.DoesNotContain(await RunAsync(w, World.Start.AddDays(-4)), m => m.To == World.HireEmail && !m.Subject.Contains("งานประจำวัน"));
    }

    [Fact]
    public async Task Digest_is_one_email_per_person()
    {
        using var w = new World();
        var sent = await RunAsync(w, World.Start.AddDays(-6));
        var digest = Assert.Single(sent, m => m.To == World.It && m.Subject.Contains("งานประจำวัน"));
        Assert.Contains("ACCOUNT_SSO", digest.HtmlBody);
        Assert.Contains("IT_NOTEBOOK", digest.HtmlBody);
    }

    [Fact]
    public async Task Unready_blocking_tasks_alert_the_owner_and_hr_at_d3()
    {
        using var w = new World();
        var sent = await RunAsync(w, World.Start.AddDays(-3));
        Assert.Contains(sent, m => m.To == World.It && m.Subject.Contains("ยังไม่พร้อม"));
        Assert.Contains(sent, m => m.To == World.Hr && m.Subject.Contains("ยังไม่พร้อม"));
    }

    [Fact]
    public async Task Manager_is_reminded_on_23_may_and_hr_when_overdue()
    {
        using var w = new World();
        Assert.DoesNotContain(await RunAsync(w, new DateOnly(2027, 5, 22)), m => m.Subject.Contains("ทดลองงาน"));
        Assert.Contains(await RunAsync(w, new DateOnly(2027, 5, 23)), m => m.To == World.Manager && m.Subject.Contains("ทดลองงาน"));
        Assert.Contains(await RunAsync(w, new DateOnly(2027, 5, 31)), m => m.To == World.Hr && m.Subject.Contains("เลยกำหนด"));
    }

    [Fact]
    public async Task Cancelled_plan_gets_nothing()
    {
        using var w = new World();
        w.Plan.Status = PlanStatus.Cancelled;
        await w.Db.SaveChangesAsync();
        Assert.Empty(await RunAsync(w, World.Start.AddDays(-7)));
    }
}
