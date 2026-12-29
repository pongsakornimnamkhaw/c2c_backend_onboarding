using FluentValidation;
using Onboarding.Application.Dashboard;
using Onboarding.Domain.Common;
using Onboarding.Domain.Enums;

namespace Onboarding.UnitTests.DevB;

/// <summary>TEAM_PLAN B1–B3: แจ้งงานติด ข้อมูลผู้ติดต่อ และอีเมลติดตาม</summary>
public class FollowUpTests
{
    [Fact]
    public async Task Block_byAssignee_keepsStatusAndShowsWhoItWaitsFor()
    {
        using var w = new World();
        var task = w.Task("ACCOUNT_SSO");

        await w.As(World.It).Handovers.BlockAsync(task.Id, "  รอ HR ยืนยันชื่อ  ", null, "hr");

        Assert.Equal((PlanTaskStatus.Todo, "รอ HR ยืนยันชื่อ", w.HrTeam.Id),
            (task.Status, task.BlockedReason, task.BlockedWaitingTeamId));
        var item = (await w.Tasks.ListAsync("team", null, null)).Single(t => t.Id == task.Id);
        Assert.Equal(("รอ HR ยืนยันชื่อ", "ฝ่ายบุคคล"), (item.Blocked!.Reason, item.Blocked.WaitingOnTeamName));
    }

    [Fact]
    public async Task Block_requiresAssigneeReasonAndKnownTeam()
    {
        using var w = new World();
        var id = w.Task("ACCOUNT_SSO").Id;

        await Assert.ThrowsAsync<ForbiddenException>(() => w.As(World.Manager).Handovers.BlockAsync(id, "x", null, null));
        await Assert.ThrowsAsync<ValidationException>(() => w.As(World.It).Handovers.BlockAsync(id, " ", null, null));
        await Assert.ThrowsAsync<ValidationException>(() => w.As(World.It).Handovers.BlockAsync(id, "x", null, "NOPE"));
        await Assert.ThrowsAsync<ValidationException>(() => w.As(World.It).Handovers.BlockAsync(id, "x", 999, null));
        Assert.Null(w.Task("ACCOUNT_SSO").BlockedAt);

        await w.As(World.It).Handovers.BlockAsync(id, "x", w.HrTeam.Id, null);
        await Assert.ThrowsAsync<DomainException>(() => w.As(World.It).Handovers.BlockAsync(id, "y", null, null));
    }

    [Fact]
    public async Task Block_isClearedByUnblockAndByFinishingTheTask()
    {
        using var w = new World();
        var task = w.Task("ACCOUNT_SSO");
        var it = w.As(World.It).Handovers;

        await it.BlockAsync(task.Id, "x", null, "HR");
        await it.UnblockAsync(task.Id);
        Assert.Null(task.BlockedAt);
        await it.UnblockAsync(task.Id);   // ปลดซ้ำไม่ผิด

        await it.StartAsync(task.Id);
        await it.BlockAsync(task.Id, "x", null, "HR");
        await it.CompleteAsync(task.Id, null);

        Assert.Equal((null, null, null), (task.BlockedReason, task.BlockedWaitingTeamId, task.BlockedAt));
        await Assert.ThrowsAsync<DomainException>(() => it.BlockAsync(task.Id, "x", null, null));
    }

    [Fact]
    public async Task Blocked_task_putsThePlanInNeedsAttention()
    {
        using var w = new World(World.At(2027, 1, 17));
        var today = new DateOnly(2027, 1, 17);
        Assert.NotEqual(DashboardQueries.NeedsAttention, DashboardQueries.ReadinessOf(w.Plan, today));

        await w.As(World.It).Handovers.BlockAsync(w.Task("ACCOUNT_SSO").Id, "x", null, null);

        Assert.Equal(DashboardQueries.NeedsAttention, DashboardQueries.ReadinessOf(w.Plan, today));
    }

    [Fact]
    public async Task Contact_comesFromTheTeamOrTheManager()
    {
        using var w = new World();
        w.ItTeam.ContactName = "สมพงษ์";
        w.ItTeam.ContactNote = "ต่อ 401";
        await w.Db.SaveChangesAsync();

        var item = (await w.As(World.It).Tasks.ListAsync("team", null, null)).First(t => t.AssigneeTeamCode == "IT");

        Assert.Equal(("สมพงษ์", "ต่อ 401"), (item.Contact!.Name, item.Contact.Note));
    }

    [Fact]
    public async Task Followup_sendsOneEmailPerPersonPerDayToHrAndManager()
    {
        // 17 ม.ค.: ยังไม่มีงานเกินกำหนด (งานแรกครบ 18 ม.ค.) จึงเหลือเฉพาะงานติด
        using var w = new World(World.At(2027, 1, 17));
        var today = new DateOnly(2027, 1, 17);
        await w.As(World.It).Handovers.BlockAsync(w.Task("ACCOUNT_SSO").Id, "รอชื่อ <b>", null, "HR");

        await w.Notifications.QueueDailyAsync(today);
        await w.Notifications.QueueDailyAsync(today);

        var mails = FollowUps(w);
        Assert.Equal([World.Manager, World.Hr], mails.Select(m => m.To).Order(StringComparer.Ordinal));
        Assert.All(mails, m =>
        {
            Assert.Contains("ติด 1 · เกินกำหนด 0", m.Payload);
            Assert.DoesNotContain("<b>", m.Body);
        });
    }

    [Fact]
    public async Task Followup_listsOverdueTasks_andStaysQuietWhenNothingIsWrong()
    {
        using var w = new World(World.At(2027, 1, 10));
        await w.Notifications.QueueDailyAsync(new DateOnly(2027, 1, 10));
        Assert.Empty(FollowUps(w));

        await w.Notifications.QueueDailyAsync(new DateOnly(2027, 1, 28));

        Assert.All(FollowUps(w), m => Assert.Contains("เกินกำหนด 3", m.Payload));
        Assert.Equal(2, FollowUps(w).Count);
    }

    private static List<(string To, string Body, string Payload)> FollowUps(World w)
        => [.. w.Db.OutboxMessages.AsEnumerable()
            .Where(m => m.DedupeKey?.StartsWith("followup:", StringComparison.Ordinal) == true)
            .Select(m =>
            {
                using var json = System.Text.Json.JsonDocument.Parse(m.Payload);
                var root = json.RootElement;
                var body = root.GetProperty("htmlBody").GetString()!;
                return (root.GetProperty("to").GetString()!, body, root.GetProperty("subject").GetString() + body);
            })];
}
