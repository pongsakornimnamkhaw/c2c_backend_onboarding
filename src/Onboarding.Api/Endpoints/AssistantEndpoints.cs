using Onboarding.Application.Assistant;

namespace Onboarding.Api.Endpoints;

public static class AssistantEndpoints
{
    public static IEndpointRouteBuilder MapAssistantEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/me/assistant").RequireSignedIn();

        group.MapPost("/ask", async (AskAssistantRequest req, AssistantService assistant, CancellationToken ct) =>
            Results.Ok(await assistant.AskAsync(req.Question, ct)));

        return app;
    }
}
