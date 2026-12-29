using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auditing;
using Onboarding.Application.Security;
using Onboarding.Domain.Common;
using Onboarding.Domain.Enums;

namespace Onboarding.Api.Endpoints.Hr;

public static class OutboxEndpoints
{
    public static IEndpointRouteBuilder MapOutboxEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/hr/outbox");

        group.MapGet("/", async (string? status, int? limit, IOnboardingDbContext db, ScopeAuthorizer auth, CancellationToken ct) =>
        {
            await auth.RequireHrScopeAsync(null, ct);

            var parsedStatus = QueryEnum.Parse<OutboxStatus>("status", status);
            var take = Math.Clamp(limit ?? 100, 1, 500);
            var query = db.OutboxMessages.AsNoTracking();
            if (parsedStatus.HasValue) query = query.Where(m => m.Status == parsedStatus.Value);

            var items = await query
                .OrderByDescending(m => m.NextRetryAt)
                .Take(take)
                .Select(m => new
                {
                    m.Id,
                    m.Type,
                    m.Status,
                    m.Attempts,
                    m.NextRetryAt,
                    m.LastError,
                    m.DedupeKey,
                })
                .ToListAsync(ct);

            return Results.Ok(items);
        });

        group.MapPost("/{id:guid}/retry", async (
            Guid id,
            IOnboardingDbContext db,
            ScopeAuthorizer auth,
            AuditTrail audit,
            TimeProvider time,
            CancellationToken ct) =>
        {
            await auth.RequireHrScopeAsync(null, ct);

            var msg = await db.OutboxMessages.FirstOrDefaultAsync(m => m.Id == id, ct)
                ?? throw new NotFoundException("ไม่พบรายการ outbox ที่ต้องการส่งซ้ำ");

            if (msg.Status == OutboxStatus.Sent)
                throw new DomainException("รายการนี้ส่งสำเร็จไปแล้ว");

            msg.Status = OutboxStatus.Pending;
            msg.Attempts = 0;
            msg.NextRetryAt = time.GetUtcNow();
            msg.LockedUntil = null;
            msg.LastError = null;

            audit.Record("outbox_retry_requested", "outbox_messages", msg.Id, after: new { msg.Type, msg.Status });
            await db.SaveChangesAsync(ct);

            return Results.Ok(new { msg.Id, msg.Status, msg.NextRetryAt });
        });

        return app;
    }
}
