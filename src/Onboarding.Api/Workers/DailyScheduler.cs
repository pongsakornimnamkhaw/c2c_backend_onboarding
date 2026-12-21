namespace Onboarding.Api.Workers;

/// <summary>
/// ทุกวัน 08:00 (Asia/Bangkok): สรุปงานรายวัน · ข้อความน้องใหม่ D-14/D-7/D-3/D-1 ·
/// ตรวจงานจำเป็น 7/3/1 วันก่อนเริ่ม · เปิดประเมินและเตือนหัวหน้า (สเปกหัวข้อ 13)
/// </summary>
public class DailyScheduler : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => Task.CompletedTask; // TODO: schedule + TimeProvider
}
