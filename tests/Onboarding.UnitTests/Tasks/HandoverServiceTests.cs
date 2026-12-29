using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Onboarding.Domain.Common;
using Onboarding.Domain.Enums;
using Onboarding.UnitTests.DevB;

namespace Onboarding.UnitTests.Tasks;

public class HandoverServiceTests
{
    private static async Task<int> ScheduleNotebookAsync(World w)
    {
        var id = w.Task("IT_NOTEBOOK").Id;
        await w.As(World.It).Handovers.StartAsync(id);
        await w.Handovers.ReadyForPickupAsync(id, World.At(2027, 2, 1, 10), "ห้อง IT ชั้น 4");
        return id;
    }

    [Fact]
    public async Task T03_receive_is_refused_before_check_in_and_staff_cannot_receive_for_the_employee()
    {
        using var w = new World();
        var id = await ScheduleNotebookAsync(w);

        await Assert.ThrowsAsync<ConflictException>(() => w.AsNewHire().Handovers.ReceiveAsync(id));
        Assert.Equal(PlanTaskStatus.ReadyForPickup, w.Task("IT_NOTEBOOK").Status);

        await w.Handovers.CheckInAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => w.As(World.It).Handovers.ReceiveAsync(id));
    }

    [Theory]
    [InlineData("2027-01-31T02:00:00Z")]   // เช้าวันก่อนเริ่มงาน
    [InlineData("2027-01-31T16:59:59Z")]   // 23:59:59 น. ไทย ของวันก่อนเริ่มงาน
    public async Task CheckInAsync_beforeStartDate_isRefusedWithTheDate(string now)
    {
        using var w = new World(DateTimeOffset.Parse(now, CultureInfo.InvariantCulture));

        var ex = await Assert.ThrowsAsync<ConflictException>(() => w.AsNewHire().Handovers.CheckInAsync());

        Assert.Contains("1 ก.พ. 2570", ex.Message);
        Assert.Null(w.Plan.CheckedInAt);
    }

    [Theory]
    [InlineData("2027-01-31T17:00:00Z")]   // 00:00 น. ไทย ของวันเริ่มงาน แต่ UTC ยังเป็นวันก่อนหน้า
    [InlineData("2027-02-01T10:00:00Z")]
    [InlineData("2027-02-03T02:00:00Z")]
    public async Task CheckInAsync_onOrAfterStartDate_isAccepted(string now)
    {
        var at = DateTimeOffset.Parse(now, CultureInfo.InvariantCulture);
        using var w = new World(at);

        Assert.Equal(at, await w.AsNewHire().Handovers.CheckInAsync());
    }

    [Fact]
    public async Task CheckInAsync_afterStartDateMoved_usesTheNewDate()
    {
        using var w = new World();
        w.Hire.StartDate = World.Start.AddDays(2);
        await w.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<ConflictException>(() => w.AsNewHire().Handovers.CheckInAsync());

        w.Hire.StartDate = World.Start;
        await w.Db.SaveChangesAsync();
        Assert.Equal(w.Time.GetUtcNow(), await w.AsNewHire().Handovers.CheckInAsync());
    }

    [Fact]
    public async Task T04_issue_then_reschedule_then_double_confirm_gives_one_receipt()
    {
        using var w = new World();
        var id = await ScheduleNotebookAsync(w);
        await w.AsNewHire().Handovers.CheckInAsync();
        await w.Handovers.ReportIssueAsync(id, "ขาดสายชาร์จ");
        Assert.Contains(await w.Db.OutboxMessages.ToListAsync(), m => m.Payload.Contains(World.It));

        await w.As(World.It).Handovers.ReadyForPickupAsync(id, World.At(2027, 2, 1, 13), "ห้อง IT ชั้น 4");
        await w.AsNewHire().Handovers.ReceiveAsync(id);
        var firstAt = w.Task("IT_NOTEBOOK").CompletedAt;
        w.Time.Advance(TimeSpan.FromMinutes(5));
        await w.Handovers.ReceiveAsync(id);

        Assert.Equal(PlanTaskStatus.Received, w.Task("IT_NOTEBOOK").Status);
        Assert.Equal(firstAt, w.Task("IT_NOTEBOOK").CompletedAt);
        Assert.Equal(1, await w.Db.Handovers.CountAsync());
        Assert.Equal(1, await w.Db.AuditLogs.CountAsync(a => a.Action == "handover_received"));
        Assert.Equal(1, await w.Db.AuditLogs.CountAsync(a => a.Action == "issue_reported"));
    }

    [Fact]
    public async Task Scheduling_needs_time_and_place_and_the_assigned_team()
    {
        using var w = new World();
        var id = w.Task("IT_NOTEBOOK").Id;
        await w.As(World.It).Handovers.StartAsync(id);

        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => w.Handovers.ReadyForPickupAsync(id, null, " "));
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            w.As(World.Manager).Handovers.ReadyForPickupAsync(id, World.At(2027, 2, 1), "ห้อง IT"));
    }

    [Fact]
    public async Task It_can_record_the_company_email_when_finishing_the_account_task()
    {
        using var w = new World().As(World.It);
        var id = w.Task("ACCOUNT_SSO").Id;
        await w.Handovers.StartAsync(id);
        await w.Handovers.CompleteAsync(id, "Palm@Company.test");

        Assert.Equal("palm@company.test", w.Hire.CompanyEmail);
        Assert.Equal(PlanTaskStatus.Done, w.Task("ACCOUNT_SSO").Status);
    }

    [Fact]
    public async Task Upload_task_cannot_be_completed_before_the_document_is_approved()
    {
        using var w = new World().AsNewHire();
        var id = w.Task("DOC_ID_CARD").Id;
        await w.Handovers.StartAsync(id);
        await Assert.ThrowsAsync<ConflictException>(() => w.Handovers.CompleteAsync(id, null));
    }

    [Fact]
    public async Task Magic_link_session_cannot_act_on_staff_tasks()
    {
        using var w = new World();
        w.Db.TeamMembers.Add(new() { TeamId = w.ItTeam.Id, EmployeeEmail = World.HireEmail });
        await w.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<ForbiddenException>(() => w.AsNewHire().Handovers.StartAsync(w.Task("ACCOUNT_SSO").Id));
    }

    [Fact]
    public async Task List_separates_my_tasks_from_team_tasks()
    {
        using var w = new World();
        Assert.Equal(["ACCOUNT_SSO", "IT_NOTEBOOK"],
            (await w.As(World.It).Tasks.ListAsync("team", null, null)).Select(t => t.TaskCode).Order());
        Assert.Empty(await w.Tasks.ListAsync("mine", null, null));
        Assert.Equal(["DOC_ID_CARD"], (await w.AsNewHire().Tasks.ListAsync("mine", null, null)).Select(t => t.TaskCode));
        Assert.Empty(await w.Tasks.ListAsync("team", null, null));
    }
}
