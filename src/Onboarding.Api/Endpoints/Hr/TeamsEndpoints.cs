using Onboarding.Application.Templates;

namespace Onboarding.Api.Endpoints.Hr;

public sealed record TeamMemberRequest(string EmployeeEmail);

public static class TeamsEndpoints
{
    public static IEndpointRouteBuilder MapTeamsEndpoints(this IEndpointRouteBuilder app)
    {
        var teams = app.MapGroup("/api/hr/teams");

        teams.MapGet("/", async (TeamRoleService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListTeamsAsync(ct)));

        teams.MapPost("/", async (TeamRequest req, TeamRoleService svc, CancellationToken ct) =>
        {
            var team = await svc.CreateTeamAsync(req, ct);
            return Results.Created($"/api/hr/teams/{team.Id}", team);
        });

        teams.MapPost("/{id:int}/members", async (int id, TeamMemberRequest req, TeamRoleService svc, CancellationToken ct) =>
        {
            await svc.AddMemberAsync(id, req.EmployeeEmail, ct);
            return Results.NoContent();
        });

        teams.MapDelete("/{id:int}/members", async (int id, string employeeEmail, TeamRoleService svc, CancellationToken ct) =>
        {
            await svc.RemoveMemberAsync(id, employeeEmail, ct);
            return Results.NoContent();
        });

        var roles = app.MapGroup("/api/hr/roles");

        roles.MapGet("/", async (TeamRoleService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListUserRolesAsync(ct)));

        roles.MapPost("/", async (UserRoleRequest req, TeamRoleService svc, CancellationToken ct) =>
        {
            var role = await svc.GrantRoleAsync(req, ct);
            return Results.Created($"/api/hr/roles/{role.Id}", role);
        });

        roles.MapDelete("/{id:int}", async (int id, TeamRoleService svc, CancellationToken ct) =>
        {
            await svc.RevokeRoleAsync(id, ct);
            return Results.NoContent();
        });

        return app;
    }
}
