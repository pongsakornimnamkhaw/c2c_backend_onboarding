using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Onboarding.Application.Abstractions;

namespace Onboarding.Infrastructure.Manpower;

public enum ManpowerMode
{
    /// <summary>ค่าเริ่มต้น: ไม่ส่งอะไรออกไปข้างนอก เก็บผลไว้ (sync_status = disabled) และไม่ส่งย้อนหลังเองเมื่อเปิดใช้</summary>
    Disabled,

    /// <summary>ปลายทางจำลอง — ใช้ได้เฉพาะ Development (DI ปฏิเสธเมื่อ environment อื่น)</summary>
    Mock,

    /// <summary>ส่งจริงไป Manpower หลังผู้ดูแลทั้งสองระบบยืนยันสัญญา API แล้ว</summary>
    Live,
}

public class ManpowerOptions
{
    public ManpowerMode Mode { get; set; } = ManpowerMode.Disabled;
    public string BaseUrl { get; set; } = "";
    public string OutboundApiKey { get; set; } = "";
}

/// <summary>Mode = Disabled: ไม่มีคำขอออกไปข้างนอก (สเปกข้อ 9.2, กรณีทดสอบ T08)</summary>
public sealed class NullManpowerClient : IManpowerClient
{
    public bool IsEnabled => false;

    public Task<ManpowerSendResult> SendProbationResultAsync(ProbationResultMessage message, CancellationToken ct = default)
        => Task.FromResult(new ManpowerSendResult(ManpowerSendStatus.Disabled));
}

/// <summary>ปลายทางจำลอง: รับผลเดียวต่อ eventId (ส่งซ้ำไม่นับเพิ่ม) เหมือนที่ Manpower ต้องทำ</summary>
public sealed class MockManpowerClient(ILogger<MockManpowerClient> logger) : IManpowerClient
{
    private readonly HashSet<Guid> _received = [];

    public IReadOnlyCollection<Guid> Received => _received;

    public Task<ManpowerSendResult> SendProbationResultAsync(ProbationResultMessage message, CancellationToken ct = default)
    {
        var added = _received.Add(message.EventId);
        logger.LogInformation("Mock Manpower รับผลทดลองงาน {EventId} ({Result}) duplicate={Duplicate}",
            message.EventId, message.Result, !added);
        return Task.FromResult(new ManpowerSendResult(ManpowerSendStatus.Sent));
    }
}

/// <summary>
/// ขาออกจริง: POST {BaseUrl}/api/integrations/onboarding/probation-results ด้วย X-Api-Key
/// เรียกจาก outbox dispatcher เท่านั้น · ชื่อฟิลด์ยังเป็นข้อเสนอ ต้องตกลงสัญญากับทีม Manpower ก่อนเปิด Mode = Live
/// </summary>
public sealed class ManpowerClient(HttpClient http, IOptions<ManpowerOptions> options) : IManpowerClient
{
    public async Task<ManpowerSendResult> SendProbationResultAsync(ProbationResultMessage message, CancellationToken ct = default)
    {
        var o = options.Value;
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(o.BaseUrl), "/api/integrations/onboarding/probation-results"))
        {
            Content = JsonContent.Create(new
            {
                eventId = message.EventId,
                manpowerEmployeeId = message.ManpowerEmployeeId,
                manpowerRequestId = message.ManpowerRequestId,
                result = message.Result,
                probationEndDate = message.ProbationEndDate,
                extendedUntil = message.ExtendedUntil,
                confirmedBy = message.ConfirmedBy,
                confirmedAt = message.ConfirmedAt,
            }),
        };
        request.Headers.Add("X-Api-Key", o.OutboundApiKey);

        try
        {
            using var response = await http.SendAsync(request, ct);
            return response.IsSuccessStatusCode
                ? new ManpowerSendResult(ManpowerSendStatus.Sent)
                : new ManpowerSendResult(ManpowerSendStatus.Failed, $"HTTP {(int)response.StatusCode}");
        }
        catch (HttpRequestException ex)
        {
            return new ManpowerSendResult(ManpowerSendStatus.Failed, ex.Message);
        }
    }
}
