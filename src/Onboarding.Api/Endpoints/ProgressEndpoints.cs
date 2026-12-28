using Onboarding.Application.Common;
using Onboarding.Application.Probation;
using Onboarding.Domain.Enums;

namespace Onboarding.Api.Endpoints;

public sealed record SubmitProgressReviewRequest(
    ReviewCheckpoint? Checkpoint, IReadOnlyList<ReviewScore>? Criteria, IReadOnlyList<ReviewFocus>? Focus);

public static class ProgressEndpoints
{
    public static IEndpointRouteBuilder MapProgressEndpoints(this IEndpointRouteBuilder app)
    {
        var plans = app.MapGroup("/api/plans/{planId:int}").RequireSignedIn();

        plans.MapGet("/progress", async (int planId, ProgressReviewService reviews, CancellationToken ct) =>
            Results.Ok(await reviews.GetForPlanAsync(planId, ct)));

        plans.MapPost("/progress-reviews", async (int planId, SubmitProgressReviewRequest req, ProgressReviewService reviews, CancellationToken ct) =>
            Results.Created($"/api/plans/{planId}/progress",
                await reviews.SubmitByManagerAsync(planId, Require(req.Checkpoint), req.Criteria, req.Focus, ct)));

        var me = app.MapGroup("/api/me/progress-reviews").RequireSignedIn();

        me.MapGet("/", async (ProgressReviewService reviews, CancellationToken ct) =>
            Results.Ok(await reviews.GetMineAsync(ct)));

        me.MapPost("/", async (SubmitProgressReviewRequest req, ProgressReviewService reviews, CancellationToken ct) =>
            Results.Created("/api/me/progress-reviews",
                await reviews.SubmitSelfAsync(Require(req.Checkpoint), req.Criteria, ct)));

        return app;
    }

    private static ReviewCheckpoint Require(ReviewCheckpoint? checkpoint)
        => checkpoint ?? throw Invalid.Field("checkpoint", "กรุณาระบุรอบประเมิน");
}
