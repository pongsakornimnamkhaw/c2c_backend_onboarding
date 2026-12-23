using Onboarding.Application.Dashboard;

namespace Onboarding.Api.Endpoints.Hr;

public static class DashboardEndpoints
{
    public static IEndpointRouteBuilder MapDashboardEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/hr").RequireSignedIn();

        group.MapGet("/dashboard", async (DashboardQueries dashboard, CancellationToken ct) =>
            Results.Ok(await dashboard.GetSummaryAsync(ct)));

        group.MapGet("/new-hires", async (DashboardQueries dashboard, CancellationToken ct) =>
            Results.Ok(await dashboard.GetNewHiresAsync(ct)));

        group.MapGet("/new-hires/{id:int}", async (int id, DashboardQueries dashboard, CancellationToken ct) =>
            Results.Ok(await dashboard.GetNewHireAsync(id, ct)));

        return app;
    }
}
