using Onboarding.Application.Common;
using Onboarding.Application.Probation;
using Onboarding.Domain.Enums;

namespace Onboarding.Api.Endpoints;

public sealed record SubmitProbationRequest(
    IReadOnlyList<ProbationCriterion>? Criteria, ProbationResult? Result, int? ExtendDays, string? Comment);

public static class ProbationEndpoints
{
    public static IEndpointRouteBuilder MapProbationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/plans/{planId:int}/probation").RequireSignedIn();

        group.MapPost("/", async (int planId, SubmitProbationRequest req, ProbationService probation, CancellationToken ct) =>
        {
            var result = req.Result ?? throw Invalid.Field("result", "กรุณาระบุผลประเมิน pass, fail หรือ extend");
            var evaluation = await probation.SubmitAsync(planId, req.Criteria, result, req.ExtendDays, req.Comment, ct);
            return Results.Created($"/api/plans/{planId}/probation/{evaluation.Id}",
                new { evaluation.Id, evaluation.Round, Result = evaluation.ManagerResult });
        });

        group.MapPost("/{evaluationId:int}/confirm", async (int planId, int evaluationId, ProbationService probation, CancellationToken ct) =>
            Results.Ok(await probation.ConfirmAsync(planId, evaluationId, ct)));

        return app;
    }
}
