using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Security;

namespace Onboarding.Api.Endpoints.Hr;

public static class AuditEndpoints
{
    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/hr/audit-logs", async (
            string? entity,
            string? entityId,
            string? actorEmail,
            int? limit,
            IOnboardingDbContext db,
            ScopeAuthorizer auth,
            CancellationToken ct) =>
        {
            await auth.RequireHrScopeAsync(null, ct);

            var take = Math.Clamp(limit ?? 100, 1, 500);
            var query = db.AuditLogs.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(entity)) query = query.Where(a => a.Entity == entity);
            if (!string.IsNullOrWhiteSpace(entityId)) query = query.Where(a => a.EntityId == entityId);
            if (!string.IsNullOrWhiteSpace(actorEmail)) query = query.Where(a => a.ActorEmail == actorEmail);

            var logs = await query
                .OrderByDescending(a => a.At)
                .Take(take)
                .Select(a => new
                {
                    a.Id,
                    a.ActorEmail,
                    a.Action,
                    a.Entity,
                    a.EntityId,
                    a.Before,
                    a.After,
                    a.At,
                })
                .ToListAsync(ct);

            return Results.Ok(logs);
        });

        return app;
    }
}
