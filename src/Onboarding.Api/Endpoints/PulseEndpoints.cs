using Onboarding.Application.Pulse;
using Onboarding.Domain.Enums;

namespace Onboarding.Api.Endpoints;

public static class PulseEndpoints
{
    public static IEndpointRouteBuilder MapPulseEndpoints(this IEndpointRouteBuilder app)
    {
        var me = app.MapGroup("/api/me/pulse").RequireSignedIn();

        me.MapGet("/", async (PulseService pulse, CancellationToken ct) =>
            Results.Ok(await pulse.ListMineAsync(ct)));

        me.MapPost("/", async (SubmitPulseRequest req, PulseService pulse, CancellationToken ct) =>
        {
            var created = await pulse.SubmitAsync(req, ct);
            return Results.Created($"/api/me/pulse/{created.Id}", created);
        });

        var hr = app.MapGroup("/api/hr/pulse").RequireSignedIn();

        hr.MapGet("/", async (string? moment, PulseService pulse, CancellationToken ct) =>
            Results.Ok(await pulse.ListForHrAsync(QueryEnum.Parse<PulseMoment>("moment", moment), ct)));

        return app;
    }
}
