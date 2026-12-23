namespace Onboarding.Application.Common;

/// <summary>ทุกการนับวันใช้เขตเวลา Asia/Bangkok (สเปกข้อ 10.3 และ 13)</summary>
public static class BangkokTime
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Bangkok");

    public static DateTimeOffset Now(TimeProvider time) => TimeZoneInfo.ConvertTime(time.GetUtcNow(), Zone);

    public static DateOnly Today(TimeProvider time) => DateOnly.FromDateTime(Now(time).DateTime);

    public static DateTimeOffset? Local(DateTimeOffset? value)
        => value is null ? null : TimeZoneInfo.ConvertTime(value.Value, Zone);
}
