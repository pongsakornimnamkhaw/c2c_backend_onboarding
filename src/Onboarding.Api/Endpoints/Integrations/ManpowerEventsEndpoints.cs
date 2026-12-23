using Onboarding.Application.Integrations;

namespace Onboarding.Api.Endpoints.Integrations;

public static class ManpowerEventsEndpoints
{
    public static IEndpointRouteBuilder MapManpowerEventsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/integrations/manpower/events", async (
            ManpowerInboundEvent evt,
            ManpowerEventHandler handler,
            CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(evt, ct);
            if (result.Duplicate)
                return Results.Ok(new { duplicate = true });

            return Results.Accepted(value: new
            {
                newHireId = result.NewHireId,
                planId = result.PlanId,
                planStatus = result.PlanStatus,
            });
        });

        return app;
    }
}
