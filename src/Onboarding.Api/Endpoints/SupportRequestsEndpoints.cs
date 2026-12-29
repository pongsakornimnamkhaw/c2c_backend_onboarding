using Onboarding.Application.Support;
using Onboarding.Domain.Enums;

namespace Onboarding.Api.Endpoints;

public static class SupportRequestsEndpoints
{
    public static IEndpointRouteBuilder MapSupportRequestsEndpoints(this IEndpointRouteBuilder app)
    {
        var me = app.MapGroup("/api/me/support-requests").RequireSignedIn();

        me.MapGet("/", async (SupportRequestService support, CancellationToken ct) =>
            Results.Ok(await support.ListMineAsync(ct)));

        me.MapPost("/", async (CreateSupportRequest req, SupportRequestService support, CancellationToken ct) =>
        {
            var created = await support.CreateAsync(req, ct);
            return Results.Created($"/api/me/support-requests/{created.Id}", created);
        });

        var team = app.MapGroup("/api/support-requests").RequireSignedIn();

        team.MapGet("/", async (string? status, SupportRequestService support, CancellationToken ct) =>
            Results.Ok(await support.ListForMyTeamsAsync(QueryEnum.Parse<SupportRequestStatus>("status", status), ct)));

        team.MapPost("/{id:int}/start", async (int id, SupportRequestService support, CancellationToken ct) =>
            Results.Ok(await support.StartAsync(id, ct)));

        team.MapPost("/{id:int}/resolve", async (int id, ResolveSupportRequest req, SupportRequestService support, CancellationToken ct) =>
            Results.Ok(await support.ResolveAsync(id, req, ct)));

        return app;
    }
}
