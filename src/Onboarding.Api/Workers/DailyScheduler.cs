using Onboarding.Application.Common;
using Onboarding.Application.Notifications;

namespace Onboarding.Api.Workers;

/// <summary>
/// ทุกวัน 08:00 (Asia/Bangkok): สรุปงานรายวัน · ข้อความน้องใหม่ D-14/D-7/D-3/D-1 ·
/// ตรวจงานขวางวันแรก 7/3/1 วันก่อนเริ่ม · เตือนประเมินทดลองงาน (สเปกหัวข้อ 13)
/// สตาร์ตหลัง 08:00 จะรันชดเชยทันที — dedupe key กันส่งซ้ำ ทั้งตอนรีสตาร์ตและหลาย instance
/// </summary>
public sealed class DailyScheduler(IServiceScopeFactory scopeFactory, TimeProvider time, ILogger<DailyScheduler> logger) : BackgroundService
{
    private const int RunHour = 8;

    public static TimeSpan DelayUntilNextRun(DateTimeOffset utcNow)
    {
        var local = TimeZoneInfo.ConvertTime(utcNow, BangkokTime.Zone);
        var next = new DateTimeOffset(local.Year, local.Month, local.Day, RunHour, 0, 0, local.Offset);
        if (next <= local) next = next.AddDays(1);
        return next - utcNow;
    }

    /// <returns>จำนวนอีเมลที่เข้าคิว</returns>
    public async Task<int> RunOnceAsync(CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
        return await notifications.QueueDailyAsync(BangkokTime.Today(time), ct);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (BangkokTime.Now(time).Hour >= RunHour) await RunSafelyAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(DelayUntilNextRun(time.GetUtcNow()), time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            await RunSafelyAsync(stoppingToken);
        }
    }

    private async Task RunSafelyAsync(CancellationToken ct)
    {
        try
        {
            var queued = await RunOnceAsync(ct);
            logger.LogInformation("DailyScheduler queued {Count} emails", queued);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // รอบถัดไปลองใหม่ได้: dedupe key กันส่งซ้ำ
            logger.LogError(ex, "DailyScheduler run failed");
        }
    }
}
