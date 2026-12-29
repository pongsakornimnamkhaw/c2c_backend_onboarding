using Onboarding.Application.Templates;
using Onboarding.Domain.Enums;

namespace Onboarding.Api.Endpoints.Hr;

public static class TemplatesEndpoints
{
    public static IEndpointRouteBuilder MapTemplatesEndpoints(this IEndpointRouteBuilder app)
    {
        var templates = app.MapGroup("/api/hr/templates");

        templates.MapGet("/", async (string? employmentType, bool? activeOnly, TemplateService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAsync(QueryEnum.Parse<EmploymentType>("employmentType", employmentType), activeOnly ?? false, ct)));

        templates.MapPost("/", async (CreateTemplateVersionRequest req, TemplateService svc, CancellationToken ct) =>
        {
            var created = await svc.CreateVersionAsync(req, ct);
            return Results.Created($"/api/hr/templates/{created.Id}", new { created.Id, created.Version, created.IsActive });
        });

        templates.MapPost("/{id:int}/activate", async (int id, TemplateService svc, CancellationToken ct) =>
        {
            await svc.ActivateAsync(id, ct);
            return Results.NoContent();
        });

        var benefits = app.MapGroup("/api/hr/benefits");

        benefits.MapGet("/", async (string? employmentType, BenefitRuleService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAsync(QueryEnum.Parse<EmploymentType>("employmentType", employmentType), ct)));

        benefits.MapPost("/", async (BenefitRuleRequest req, BenefitRuleService svc, CancellationToken ct) =>
        {
            var created = await svc.CreateAsync(req, ct);
            return Results.Created($"/api/hr/benefits/{created.Id}", created);
        });

        benefits.MapPut("/{id:int}", async (int id, BenefitRuleRequest req, BenefitRuleService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateAsync(id, req, ct)));

        benefits.MapDelete("/{id:int}", async (int id, BenefitRuleService svc, CancellationToken ct) =>
        {
            await svc.DeleteAsync(id, ct);
            return Results.NoContent();
        });

        var firstDay = app.MapGroup("/api/hr/first-day-info");

        firstDay.MapGet("/", async (FirstDayInfoService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAsync(ct)));

        firstDay.MapPost("/", async (FirstDayInfoRequest req, FirstDayInfoService svc, CancellationToken ct) =>
        {
            var created = await svc.CreateAsync(req, ct);
            return Results.Created($"/api/hr/first-day-info/{created.Id}", created);
        });

        firstDay.MapPut("/{id:int}", async (int id, FirstDayInfoRequest req, FirstDayInfoService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateAsync(id, req, ct)));

        firstDay.MapDelete("/{id:int}", async (int id, FirstDayInfoService svc, CancellationToken ct) =>
        {
            await svc.DeleteAsync(id, ct);
            return Results.NoContent();
        });

        return app;
    }
}
