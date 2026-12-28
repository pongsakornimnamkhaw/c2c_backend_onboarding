using Onboarding.Application.Assistant;

namespace Onboarding.Api.Endpoints.Hr;

public static class FaqEndpoints
{
    public static IEndpointRouteBuilder MapFaqEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/hr/faqs").RequireSignedIn();

        group.MapGet("/", async (FaqService faqs, CancellationToken ct) =>
            Results.Ok(await faqs.ListAsync(ct)));

        group.MapPost("/", async (FaqRequest req, FaqService faqs, CancellationToken ct) =>
        {
            var created = await faqs.CreateAsync(req, ct);
            return Results.Created($"/api/hr/faqs/{created.Id}", created);
        });

        group.MapPut("/{id:int}", async (int id, FaqRequest req, FaqService faqs, CancellationToken ct) =>
            Results.Ok(await faqs.UpdateAsync(id, req, ct)));

        group.MapDelete("/{id:int}", async (int id, FaqService faqs, CancellationToken ct) =>
        {
            await faqs.DeleteAsync(id, ct);
            return Results.NoContent();
        });

        return app;
    }
}
