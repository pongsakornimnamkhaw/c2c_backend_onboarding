using Onboarding.Application.Plans;
using Onboarding.Domain.Entities;

namespace Onboarding.UnitTests.Plans;

public class DueDateCalculatorTests
{
    private static readonly DateOnly Start = new(2027, 2, 1);

    // ตัวอย่างในเอกสาร: มะปรางเริ่มงาน 1 ก.พ. 2570 (ค.ศ. 2027)
    [Theory]
    [InlineData(-3, "2027-01-29")]   // เตรียม Notebook
    [InlineData(-1, "2027-01-31")]   // ตรวจเอกสาร
    [InlineData(0, "2027-02-01")]    // ปฐมนิเทศ
    [InlineData(7, "2027-02-08")]    // ติดตามสัปดาห์แรก
    public void TaskDueDate_is_start_plus_offset(int offset, string expected)
        => Assert.Equal(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), DueDateCalculator.TaskDueDate(Start, offset));

    // สเปก T06
    [Fact]
    public void Probation_119_days_from_1_Feb_ends_30_May_and_alerts_23_May()
    {
        var due = DueDateCalculator.ProbationDueDate(Start, 119);
        Assert.Equal(new DateOnly(2027, 5, 30), due);
        Assert.Equal(new DateOnly(2027, 5, 23), DueDateCalculator.ProbationAlertDate(Start, due));
    }

    // สเปก T07
    [Fact]
    public void Probation_dates_move_when_start_moves_one_day()
    {
        var start = new DateOnly(2027, 2, 2);
        var due = DueDateCalculator.ProbationDueDate(start, 119);
        Assert.Equal(new DateOnly(2027, 5, 31), due);
        Assert.Equal(new DateOnly(2027, 5, 24), DueDateCalculator.ProbationAlertDate(start, due));
    }

    [Fact]
    public void Alert_date_is_never_before_start_date()
    {
        var due = DueDateCalculator.ProbationDueDate(Start, 3);            // 3 ก.พ.
        Assert.Equal(Start, DueDateCalculator.ProbationAlertDate(Start, due));
    }

    [Fact]
    public void Probation_days_must_be_positive()
        => Assert.Throws<ArgumentOutOfRangeException>(() => DueDateCalculator.ProbationDueDate(Start, 0));

    // ตัวอย่างในเอกสาร: เลื่อนเริ่มงานเป็น 8 ก.พ. → งาน -3 เป็น 5 ก.พ. แต่ต้องไม่แตะงานที่ HR ตั้งวันเอง
    [Fact]
    public void Reschedule_recalculates_but_respects_overrides()
    {
        var notebook = Task("NOTEBOOK", -3, new DateOnly(2027, 1, 29), overridden: false);
        var email = Task("EMAIL", -3, new DateOnly(2027, 1, 30), overridden: true);   // HR ตกลงวันกับ IT ไว้

        var skipped = DueDateCalculator.Reschedule([notebook, email], new DateOnly(2027, 2, 8));

        Assert.Equal(new DateOnly(2027, 2, 5), notebook.DueDate);
        Assert.Equal(new DateOnly(2027, 1, 30), email.DueDate);
        Assert.Same(email, Assert.Single(skipped));
    }

    private static PlanTask Task(string code, int offset, DateOnly due, bool overridden) => new()
    {
        TaskCode = code, Title = code, AssigneeType = Onboarding.Domain.Enums.AssigneeType.Team, AssigneeTeamId = 1,
        OffsetDays = offset, DueDate = due, DueDateOverridden = overridden,
    };
}
