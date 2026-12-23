namespace Onboarding.Application.Abstractions;

/// <summary>ขาออกไป Manpower — ส่งเฉพาะผลที่ HR ยืนยันแล้ว ไม่มีฟิลด์สั่งเปลี่ยนสถานะตำแหน่ง (สเปกหัวข้อ 9.2)</summary>
public interface IManpowerClient
{
    /// <summary>false = ปิดการส่ง (Manpower:Mode = Disabled)</summary>
    bool IsEnabled => true;

    Task<ManpowerSendResult> SendProbationResultAsync(ProbationResultMessage message, CancellationToken ct = default);
}

/// <param name="EventId">รหัสเดียวกันเมื่อส่งซ้ำ (ใช้ OutboxMessage.Id) · ผลประเมินรอบใหม่ใช้รหัสใหม่</param>
/// <param name="Result">passed | failed | extended</param>
public sealed record ProbationResultMessage(
    Guid EventId,
    string ManpowerEmployeeId,
    string? ManpowerRequestId,
    string Result,
    DateOnly ProbationEndDate,
    DateOnly? ExtendedUntil,
    string ConfirmedBy,
    DateTimeOffset ConfirmedAt);

public enum ManpowerSendStatus
{
    /// <summary>ปิดการส่งอยู่ (Manpower:Mode = Disabled) — ไม่มีคำขอออกไปข้างนอก, sync_status = disabled</summary>
    Disabled,
    Sent,
    Failed,
}

public sealed record ManpowerSendResult(ManpowerSendStatus Status, string? Error = null);
