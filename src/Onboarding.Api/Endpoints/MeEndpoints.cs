using Microsoft.AspNetCore.Mvc;
using Onboarding.Application.Auth;
using Onboarding.Application.Documents;
using Onboarding.Application.Tasks;

namespace Onboarding.Api.Endpoints;

public sealed record ReportIssueRequest(string? Reason);

public static class MeEndpoints
{
    public static IEndpointRouteBuilder MapMeEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/me").RequireSignedIn();

        group.MapGet("/plan", async (MyPortalQueries portal, CancellationToken ct) => Results.Ok(await portal.GetPlanAsync(ct)));

        group.MapGet("/benefits", async (MyPortalQueries portal, CancellationToken ct) => Results.Ok(await portal.GetBenefitsAsync(ct)));

        group.MapPost("/pdpa-accept", async (MagicLinkService links, CancellationToken ct) =>
            Results.Ok(new { AcceptedAt = await links.AcceptPdpaAsync(ct) }));

        group.MapPost("/check-in", async (HandoverService handovers, CancellationToken ct) =>
            Results.Ok(new { CheckedInAt = await handovers.CheckInAsync(ct) }));

        // SessionGuard กัน CSRF ของ cookie แทน antiforgery token
        group.MapPost("/documents", async ([FromForm] int taskId, IFormFile file, DocumentReviewService documents, CancellationToken ct) =>
        {
            await using var content = file.OpenReadStream();
            var id = await documents.UploadAsync(taskId, file.FileName, content, ct);
            return Results.Created($"/api/documents/{id}/download-url", new { Id = id });
        })
        .DisableAntiforgery()
        .WithMetadata(new RequestSizeLimitAttribute(DocumentReviewService.MaxBytes + 1024 * 1024));

        group.MapPost("/tasks/{id:int}/receive", async (int id, HandoverService handovers, CancellationToken ct) =>
        {
            var task = await handovers.ReceiveAsync(id, ct);
            return Results.Ok(new { task.Id, task.Status });
        });

        group.MapPost("/tasks/{id:int}/report-issue", async (int id, ReportIssueRequest req, HandoverService handovers, CancellationToken ct) =>
        {
            var task = await handovers.ReportIssueAsync(id, req.Reason, ct);
            return Results.Ok(new { task.Id, task.Status });
        });

        return app;
    }
}
