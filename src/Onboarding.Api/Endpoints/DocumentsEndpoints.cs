using Onboarding.Application.Common;
using Onboarding.Application.Documents;

namespace Onboarding.Api.Endpoints;

public sealed record ReviewDocumentRequest(string? Decision, string? Reason);

public static class DocumentsEndpoints
{
    public static IEndpointRouteBuilder MapDocumentsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/documents").RequireSignedIn();

        group.MapGet("/{id:int}/download-url", async (int id, DocumentReviewService documents, CancellationToken ct) =>
            Results.Ok(await documents.CreateDownloadUrlAsync(id, ct)));

        group.MapPost("/{id:int}/review", async (int id, ReviewDocumentRequest req, DocumentReviewService documents, CancellationToken ct) =>
        {
            if (req.Decision is not ("approved" or "rejected"))
                throw Invalid.Field("decision", "decision ต้องเป็น approved หรือ rejected");
            await documents.ReviewAsync(id, req.Decision == "approved", req.Reason, ct);
            return Results.NoContent();
        });

        return app;
    }
}
