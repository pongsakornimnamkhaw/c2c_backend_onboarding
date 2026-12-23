namespace Onboarding.Application.Outbox;

/// <summary>โครงสร้าง JSON กลางของ OutboxTypes.Email ใช้ร่วมกันระหว่าง Dev A (OutboxDispatcher) และ Dev B (NotificationService/DailyScheduler)</summary>
public sealed record EmailOutboxPayload(string To, string Subject, string HtmlBody);

/// <summary>กติกา Exponential Backoff ตามสเปกข้อ 9.2 (1, 5, 15, 60 นาที แล้วทุก 6 ชม. สูงสุด 10 ครั้ง → dead)</summary>
public static class OutboxRetryPolicy
{
    public const int MaxAttempts = 10;

    public static TimeSpan GetBackoffDelay(int attemptNumber) => attemptNumber switch
    {
        <= 1 => TimeSpan.FromMinutes(1),
        2 => TimeSpan.FromMinutes(5),
        3 => TimeSpan.FromMinutes(15),
        4 => TimeSpan.FromMinutes(60),
        _ => TimeSpan.FromHours(6),
    };
}
