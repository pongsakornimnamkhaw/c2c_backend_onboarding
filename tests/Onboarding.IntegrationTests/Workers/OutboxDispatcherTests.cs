using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Onboarding.Api.Workers;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Outbox;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;
using Onboarding.Infrastructure.Manpower;

namespace Onboarding.IntegrationTests.Workers;

/// <summary>ทดสอบ OutboxDispatcher: ส่งอีเมล, T08 (Disabled / Mock Idempotent), Exponential Backoff และ Dead หลังครบ 10 ครั้ง</summary>
public class OutboxDispatcherTests
{
    private static readonly DateTimeOffset Now = new(2027, 5, 30, 14, 0, 0, TimeSpan.FromHours(7));

    private sealed class FakeEmailSender(bool shouldFail = false) : IEmailSender
    {
        public List<(string To, string Subject)> Sent { get; } = [];

        public Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default)
        {
            if (shouldFail) throw new InvalidOperationException("SMTP down");
            Sent.Add((to, subject));
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Email_message_succeeds_and_marks_sent()
    {
        var time = new FakeTimeProvider(Now);
        var email = new FakeEmailSender();
        var msg = new OutboxMessage
        {
            Type = OutboxTypes.Email,
            Payload = JsonSerializer.Serialize(new EmailOutboxPayload("palm@example.com", "ยินดีต้อนรับ", "<p>Hi</p>")),
        };

        await OutboxDispatcher.ProcessMessageAsync(msg, email, new NullManpowerClient(), time);

        Assert.Equal(OutboxStatus.Sent, msg.Status);
        Assert.Null(msg.LockedUntil);
        Assert.Single(email.Sent);
    }

    [Fact]
    public async Task T08_disabled_manpower_does_not_send_and_mock_is_idempotent_on_retry()
    {
        var time = new FakeTimeProvider(Now);
        var email = new FakeEmailSender();
        var payload = JsonSerializer.Serialize(new ProbationResultMessage(
            Guid.Empty, "EMP-000123", "MPR-2027-0042", "passed",
            new DateOnly(2027, 5, 30), null, "hr@company.com", Now));
        var msg = new OutboxMessage { Type = OutboxTypes.ManpowerProbationResult, Payload = payload };

        // 1. ปิดการส่งอยู่: ไม่ยิงออก และไม่เพิ่ม attempts
        await OutboxDispatcher.ProcessMessageAsync(msg, email, new NullManpowerClient(), time);
        Assert.Equal(OutboxStatus.Pending, msg.Status);
        Assert.Equal(0, msg.Attempts);

        // 2. เปิด Mock และส่งซ้ำด้วย eventId เดิม: ปลายทางบันทึกครั้งเดียว
        var mock = new MockManpowerClient(NullLogger<MockManpowerClient>.Instance);
        await OutboxDispatcher.ProcessMessageAsync(msg, email, mock, time);
        await OutboxDispatcher.ProcessMessageAsync(msg, email, mock, time);

        Assert.Equal(OutboxStatus.Sent, msg.Status);
        Assert.Single(mock.Received, msg.Id);
    }

    [Fact]
    public async Task Failing_message_uses_exponential_backoff_and_becomes_dead_at_max_attempts()
    {
        var time = new FakeTimeProvider(Now);
        var email = new FakeEmailSender(shouldFail: true);
        var msg = new OutboxMessage
        {
            Type = OutboxTypes.Email,
            Payload = JsonSerializer.Serialize(new EmailOutboxPayload("palm@example.com", "Subj", "Body")),
        };

        await OutboxDispatcher.ProcessMessageAsync(msg, email, new NullManpowerClient(), time);
        Assert.Equal(OutboxStatus.Pending, msg.Status);
        Assert.Equal(1, msg.Attempts);
        Assert.Equal(Now.AddMinutes(1), msg.NextRetryAt);

        for (var i = 2; i <= OutboxRetryPolicy.MaxAttempts; i++)
            await OutboxDispatcher.ProcessMessageAsync(msg, email, new NullManpowerClient(), time);

        Assert.Equal(OutboxStatus.Dead, msg.Status);
        Assert.Equal(OutboxRetryPolicy.MaxAttempts, msg.Attempts);
        Assert.Null(msg.NextRetryAt);
        Assert.Equal("SMTP down", msg.LastError);
    }
}
