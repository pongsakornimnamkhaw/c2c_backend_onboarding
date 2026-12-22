using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.UnitTests.Tasks;

/// <summary>กติกาสถานะงานตามสเปกหัวข้อ 10.2 และกรณีทดสอบ T03/T04/T05</summary>
public class PlanTaskTransitionTests
{
    private static readonly DateTimeOffset Now = new(2027, 2, 1, 9, 10, 0, TimeSpan.FromHours(7));

    private static PlanTask Task(bool handover = false, bool mandatory = false, PlanTaskStatus status = PlanTaskStatus.Todo) => new()
    {
        TaskCode = "T", Title = "t", AssigneeType = AssigneeType.Team, AssigneeTeamId = 1,
        RequiresHandover = handover, IsMandatory = mandatory, Status = status,
    };

    [Fact]
    public void General_task_goes_todo_to_in_progress_to_done()
    {
        var t = Task();
        t.Start();
        Assert.Equal(PlanTaskStatus.InProgress, t.Status);
        t.Complete("non@example.com", Now);
        Assert.Equal(PlanTaskStatus.Done, t.Status);
        Assert.Equal("non@example.com", t.CompletedBy);
    }

    [Fact]
    public void Handover_task_cannot_be_closed_with_the_generic_complete()
    {
        var t = Task(handover: true, status: PlanTaskStatus.InProgress);
        Assert.Throws<DomainException>(() => t.Complete("it@example.com", Now));
    }

    // T03: IT เตรียมเสร็จแล้ว แต่พนักงานรับก่อนมีนัดไม่ได้
    [Theory]
    [InlineData(PlanTaskStatus.Todo)]
    [InlineData(PlanTaskStatus.InProgress)]
    public void Receive_is_rejected_before_the_team_has_set_the_appointment(PlanTaskStatus status)
    {
        var t = Task(handover: true, status: status);
        Assert.Throws<DomainException>(() => t.Receive("mapraang@example.com", Now));
    }

    [Fact]
    public void Handover_flow_ready_then_received_records_who_and_when()
    {
        var t = Task(handover: true, status: PlanTaskStatus.InProgress);
        t.MarkReadyForPickup();
        Assert.Equal(PlanTaskStatus.ReadyForPickup, t.Status);
        t.Receive("mapraang@example.com", Now);
        Assert.Equal(PlanTaskStatus.Received, t.Status);
        Assert.Equal(Now, t.CompletedAt);
    }

    // T04: แจ้งปัญหา → ทีมแก้ → นัดใหม่ → รับจริงครั้งเดียว
    [Fact]
    public void Issue_then_new_appointment_then_received()
    {
        var t = Task(handover: true, status: PlanTaskStatus.ReadyForPickup);
        t.ReportIssue("ขาดสายชาร์จ");
        Assert.Equal(PlanTaskStatus.IssueReported, t.Status);
        Assert.Throws<DomainException>(() => t.Receive("mapraang@example.com", Now));   // ยังไม่มีนัดใหม่

        t.MarkReadyForPickup();
        t.Receive("mapraang@example.com", Now);
        Assert.Equal(PlanTaskStatus.Received, t.Status);
        Assert.Throws<DomainException>(() => t.Receive("mapraang@example.com", Now));   // กดซ้ำไม่ได้
    }

    [Fact]
    public void Report_issue_needs_a_reason()
    {
        var t = Task(handover: true, status: PlanTaskStatus.ReadyForPickup);
        Assert.Throws<ArgumentException>(() => t.ReportIssue("  "));
    }

    [Fact]
    public void Non_handover_task_cannot_use_handover_transitions()
    {
        var t = Task(status: PlanTaskStatus.InProgress);
        Assert.Throws<DomainException>(() => t.MarkReadyForPickup());
    }

    // T05: งานบังคับห้ามข้าม
    [Fact]
    public void Mandatory_task_cannot_be_skipped_but_optional_can()
    {
        Assert.Throws<DomainException>(() => Task(mandatory: true).Skip());
        var optional = Task();
        optional.Skip();
        Assert.Equal(PlanTaskStatus.Skipped, optional.Status);
    }

    // T10: ยกเลิกทั้งแผน งานค้างเป็น skipped (แม้เป็นงานบังคับ) แต่งานที่จบแล้วคงเดิม
    [Fact]
    public void Cancelling_the_plan_skips_open_tasks_even_mandatory_and_keeps_finished_ones()
    {
        var open = Task(mandatory: true, status: PlanTaskStatus.InProgress);
        var done = Task(status: PlanTaskStatus.Done);
        open.SkipBecausePlanCancelled();
        done.SkipBecausePlanCancelled();
        Assert.Equal(PlanTaskStatus.Skipped, open.Status);
        Assert.Equal(PlanTaskStatus.Done, done.Status);
    }

    // T07: เลื่อนวันเริ่มงาน คืนงานที่รอรับเป็น in_progress
    [Fact]
    public void Reschedule_returns_ready_for_pickup_to_in_progress_only()
    {
        var ready = Task(handover: true, status: PlanTaskStatus.ReadyForPickup);
        var todo = Task(handover: true, status: PlanTaskStatus.Todo);
        ready.ReturnToInProgressForReschedule();
        todo.ReturnToInProgressForReschedule();
        Assert.Equal(PlanTaskStatus.InProgress, ready.Status);
        Assert.Equal(PlanTaskStatus.Todo, todo.Status);
    }
}
