using FluentValidation;
using Onboarding.Application.Probation;
using Onboarding.Domain.Common;
using Onboarding.Domain.Enums;

namespace Onboarding.UnitTests.DevB;

/// <summary>TEAM_PLAN B4 และ B6: ประเมินรอบ 45/90 ประเมินตัวเอง และเตือนก่อนครบรอบ</summary>
public class ProgressReviewTests
{
    private static readonly ReviewScore[] Scores =
        [.. new[] { "งาน", "เรียนรู้", "ทีม", "วินัย" }.Select(name => new ReviewScore(name, 3, "ตัวอย่างงาน"))];

    private static readonly ReviewScore[] SelfScores = [.. Scores.Select(c => c with { Score = 4, Evidence = null })];

    [Fact]
    public async Task Manager_seesSelfReviewOnlyAfterSubmittingTheSameRound()
    {
        using var w = new World(World.At(2027, 3, 16));
        await w.AsNewHire().Reviews.SubmitSelfAsync(ReviewCheckpoint.Day45, SelfScores);

        Assert.Empty(await w.As(World.Manager).Reviews.GetForPlanAsync(w.Plan.Id));
        var forHr = Assert.Single(await w.As(World.Hr).Reviews.GetForPlanAsync(w.Plan.Id));
        Assert.Equal("ปาล์ม ใจดี", forHr.SubmittedBy);   // ไม่ส่งอีเมลส่วนตัวออกไป

        await w.As(World.Manager).Reviews.SubmitByManagerAsync(
            w.Plan.Id, ReviewCheckpoint.Day45, Scores, [new ReviewFocus("เรียนรู้", "ฝึกระบบ", "พี่เลี้ยง")]);

        var seen = await w.Reviews.GetForPlanAsync(w.Plan.Id);
        Assert.Equal([ReviewerType.Self, ReviewerType.Manager], seen.Select(r => r.Reviewer).Order().Reverse());
        Assert.Equal("ฝึกระบบ", seen.Single(r => r.Reviewer == ReviewerType.Manager).Focus.Single().Action);
    }

    [Fact]
    public async Task Employee_readsOnlyOwnReviews()
    {
        using var w = new World(World.At(2027, 3, 16));
        await w.As(World.Manager).Reviews.SubmitByManagerAsync(w.Plan.Id, ReviewCheckpoint.Day45, Scores, null);
        await w.AsNewHire().Reviews.SubmitSelfAsync(ReviewCheckpoint.Day45, SelfScores);

        var mine = Assert.Single(await w.AsNewHire().Reviews.GetMineAsync());

        Assert.Equal((ReviewCheckpoint.Day45, ReviewerType.Self), (mine.Checkpoint, mine.Reviewer));
    }

    [Fact]
    public async Task Submit_twiceForTheSameRound_isRefused()
    {
        using var w = new World();
        await w.As(World.Manager).Reviews.SubmitByManagerAsync(w.Plan.Id, ReviewCheckpoint.Day45, Scores, null);
        await Assert.ThrowsAsync<ConflictException>(() =>
            w.Reviews.SubmitByManagerAsync(w.Plan.Id, ReviewCheckpoint.Day45, Scores, null));

        await w.AsNewHire().Reviews.SubmitSelfAsync(ReviewCheckpoint.Final, SelfScores);
        await Assert.ThrowsAsync<ConflictException>(() => w.Reviews.SubmitSelfAsync(ReviewCheckpoint.Final, SelfScores));
    }

    [Fact]
    public async Task Submit_validatesWhoAndWhat()
    {
        using var w = new World();
        var id = w.Plan.Id;
        var manager = w.As(World.Manager).Reviews;

        await Assert.ThrowsAsync<ValidationException>(() => manager.SubmitByManagerAsync(id, ReviewCheckpoint.Final, Scores, null));
        await Assert.ThrowsAsync<ValidationException>(() => manager.SubmitByManagerAsync(id, ReviewCheckpoint.Day45, Scores[..3], null));
        await Assert.ThrowsAsync<ValidationException>(() => manager.SubmitByManagerAsync(
            id, ReviewCheckpoint.Day45, [.. Scores[..3], Scores[3] with { Score = 6 }], null));
        await Assert.ThrowsAsync<ValidationException>(() => manager.SubmitByManagerAsync(id, ReviewCheckpoint.Day45, SelfScores, null));
        await Assert.ThrowsAsync<ValidationException>(() => manager.SubmitByManagerAsync(
            id, ReviewCheckpoint.Day45, Scores, [new ReviewFocus("ไม่มีหัวข้อนี้", "x", null)]));
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            w.As(World.Hr).Reviews.SubmitByManagerAsync(id, ReviewCheckpoint.Day45, Scores, null));
        await Assert.ThrowsAsync<ForbiddenException>(() => w.As(World.It).Reviews.GetForPlanAsync(id));
        Assert.Empty(w.Db.ProgressReviews);
    }

    [Fact]
    public async Task GetForPlan_includesTheFinalManagerResult()
    {
        using var w = new World(World.At(2027, 5, 25));
        ProbationCriterion[] final = [.. Scores.Select(c => new ProbationCriterion(c.Name, 5, "ดีมาก"))];
        await w.As(World.Manager).Probation.SubmitAsync(w.Plan.Id, final, ProbationResult.Pass, null, null);

        var review = Assert.Single(await w.As(World.Hr).Reviews.GetForPlanAsync(w.Plan.Id));

        Assert.Equal((ReviewCheckpoint.Final, ReviewerType.Manager, 5, "ดีมาก"),
            (review.Checkpoint, review.Reviewer, review.Criteria[0].Score, review.Criteria[0].Evidence));
    }

    // เริ่มงาน 1 ก.พ. 2027 → วันที่ 45 = 17 มี.ค.
    [Theory]
    [InlineData(9, 0)]
    [InlineData(10, 2)]
    [InlineData(17, 2)]
    [InlineData(18, 0)]
    public async Task Reminder_goesToManagerAndEmployee_sevenDaysBeforeARound(int day, int expected)
    {
        using var w = new World(World.At(2027, 3, day));
        var today = new DateOnly(2027, 3, day);

        await w.Notifications.QueueDailyAsync(today);
        await w.Notifications.QueueDailyAsync(today);

        Assert.Equal(expected, Reminders(w).Count);
    }

    [Fact]
    public async Task Reminder_isSkippedForWhoeverAlreadySubmitted()
    {
        using var w = new World(World.At(2027, 3, 12));
        await w.As(World.Manager).Reviews.SubmitByManagerAsync(w.Plan.Id, ReviewCheckpoint.Day45, Scores, null);

        await w.Notifications.QueueDailyAsync(new DateOnly(2027, 3, 12));

        Assert.Contains(World.HireEmail, Assert.Single(Reminders(w)));
    }

    private static List<string> Reminders(World w)
        => [.. w.Db.OutboxMessages.AsEnumerable()
            .Where(m => m.DedupeKey?.StartsWith("review:", StringComparison.Ordinal) == true)
            .Select(m => m.Payload)];
}
