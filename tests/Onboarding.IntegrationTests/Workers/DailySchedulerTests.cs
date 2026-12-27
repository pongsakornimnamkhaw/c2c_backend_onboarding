using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Onboarding.Api.Workers;
using Onboarding.IntegrationTests.Api;
using Onboarding.IntegrationTests.Seed;

namespace Onboarding.IntegrationTests.Workers;

public class DailySchedulerTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static DateTimeOffset Bangkok(int month, int day, int hour, int minute = 0)
        => new(2027, month, day, hour, minute, 0, TimeSpan.FromHours(7));

    private static DailyScheduler Scheduler(ApiFactory app)
        => new(app.Services.GetRequiredService<IServiceScopeFactory>(), app.Time, NullLogger<DailyScheduler>.Instance);

    [Theory]
    [InlineData(7, 59, 1)]
    [InlineData(8, 0, 24 * 60)]
    [InlineData(20, 0, 12 * 60)]
    public void Next_run_is_the_next_0800_in_bangkok(int hour, int minute, int expectedMinutes)
        => Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), DailyScheduler.DelayUntilNextRun(Bangkok(1, 25, hour, minute).ToUniversalTime()));

    [Fact]
    public async Task Two_instances_on_the_same_day_queue_each_message_once()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        app.Time.SetUtcNow(Bangkok(2, 1, 9).ToUniversalTime());

        await Task.WhenAll(Scheduler(app).RunOnceAsync(), Scheduler(app).RunOnceAsync());
        var first = await app.QueryAsync(db => db.OutboxMessages.CountAsync());
        await Scheduler(app).RunOnceAsync();

        Assert.True(first > 0);
        Assert.Equal(first, await app.QueryAsync(db => db.OutboxMessages.CountAsync()));
    }

    [Fact]
    public async Task Scheduler_wakes_at_0800_bangkok()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        app.Time.AdjustTime(Bangkok(1, 25, 7, 59).ToUniversalTime());   // D-7 ก่อนเวลารัน
        using var scheduler = Scheduler(app);
        await scheduler.StartAsync(CancellationToken.None);
        await Task.Delay(200);
        Assert.Equal(0, await app.QueryAsync(db => db.OutboxMessages.CountAsync()));

        app.Time.Advance(TimeSpan.FromMinutes(1));
        for (var i = 0; i < 50 && await app.QueryAsync(db => db.OutboxMessages.CountAsync()) == 0; i++)
            await Task.Delay(100);
        await scheduler.StopAsync(CancellationToken.None);

        Assert.True(await app.QueryAsync(db => db.OutboxMessages.AnyAsync()));
    }
}
