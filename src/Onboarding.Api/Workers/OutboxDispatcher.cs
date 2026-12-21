namespace Onboarding.Api.Workers;

/// <summary>ทุก 1 นาที: ส่งรายการ pending ใน outbox_messages (อีเมล / ผลทดลองงาน) · backoff 1, 5, 15, 60 นาที แล้วทุก 6 ชม. สูงสุด 10 ครั้ง → dead</summary>
public class OutboxDispatcher : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => Task.CompletedTask; // TODO: loop + TimeProvider
}
