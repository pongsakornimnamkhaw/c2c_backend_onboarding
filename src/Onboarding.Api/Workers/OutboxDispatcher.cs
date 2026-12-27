using System.Text.Json;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Outbox;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;
using Onboarding.Infrastructure.Persistence;

namespace Onboarding.Api.Workers;

/// <summary>
/// ทุก 1 นาที: จองรายการ pending ใน outbox_messages ด้วย OutboxClaim (FOR UPDATE SKIP LOCKED)
/// แล้วส่งอีเมลหรือผลทดลองงาน · Backoff: 1, 5, 15, 60 นาที แล้วทุก 6 ชม. สูงสุด 10 ครั้ง → dead
/// </summary>
public sealed class OutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    TimeProvider time,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan ClaimLease = TimeSpan.FromMinutes(2);
    private const int BatchSize = 20;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await DispatchBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "OutboxDispatcher failed during batch poll");
            }
        }
    }

    public async Task<int> DispatchBatchAsync(CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OnboardingDbContext>();
        var emailSender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
        var manpowerClient = scope.ServiceProvider.GetRequiredService<IManpowerClient>();

        var batch = await OutboxClaim.ClaimBatchAsync(db, BatchSize, ClaimLease, time, ct);
        if (batch.Count == 0) return 0;

        foreach (var msg in batch)
            await ProcessMessageAsync(msg, emailSender, manpowerClient, time, ct);

        await db.SaveChangesAsync(ct);
        return batch.Count;
    }

    public static async Task ProcessMessageAsync(
        OutboxMessage msg,
        IEmailSender emailSender,
        IManpowerClient manpowerClient,
        TimeProvider time,
        CancellationToken ct = default)
    {
        try
        {
            switch (msg.Type)
            {
                case OutboxTypes.Email:
                    var email = JsonSerializer.Deserialize<EmailOutboxPayload>(msg.Payload, JsonOptions)
                        ?? throw new InvalidOperationException("Email payload ไม่ถูกต้อง");
                    await emailSender.SendAsync(email.To, email.Subject, email.HtmlBody, ct);
                    MarkSent(msg);
                    break;

                case OutboxTypes.ManpowerProbationResult:
                    var probation = JsonSerializer.Deserialize<ProbationResultMessage>(msg.Payload, JsonOptions)
                        ?? throw new InvalidOperationException("Probation result payload ไม่ถูกต้อง");
                    var result = await manpowerClient.SendProbationResultAsync(probation with { EventId = msg.Id }, ct);
                    switch (result.Status)
                    {
                        case ManpowerSendStatus.Sent:
                            MarkSent(msg);
                            break;
                        case ManpowerSendStatus.Disabled:
                            // ปิดการส่งอยู่: คืน lease โดยไม่เพิ่ม attempts และไม่ยิงออก (สเปกข้อ 9.2 และ T08)
                            msg.LockedUntil = null;
                            msg.NextRetryAt = time.GetUtcNow().AddHours(6);
                            break;
                        default:
                            MarkFailed(msg, result.Error ?? "Manpower delivery failed", time);
                            break;
                    }
                    break;

                default:
                    MarkFailed(msg, $"Unsupported outbox type: {msg.Type}", time);
                    break;
            }
        }
        catch (Exception ex)
        {
            MarkFailed(msg, ex.Message, time);
        }
    }

    private static void MarkSent(OutboxMessage msg)
    {
        msg.Status = OutboxStatus.Sent;
        msg.LockedUntil = null;
        msg.NextRetryAt = null;
        msg.LastError = null;
    }

    private static void MarkFailed(OutboxMessage msg, string error, TimeProvider time)
    {
        msg.Attempts++;
        msg.LockedUntil = null;
        msg.LastError = error.Length > 500 ? error[..500] : error;

        if (msg.Attempts >= OutboxRetryPolicy.MaxAttempts)
        {
            msg.Status = OutboxStatus.Dead;
            msg.NextRetryAt = null;
        }
        else
        {
            msg.Status = OutboxStatus.Pending;
            msg.NextRetryAt = time.GetUtcNow().Add(OutboxRetryPolicy.GetBackoffDelay(msg.Attempts));
        }
    }
}
