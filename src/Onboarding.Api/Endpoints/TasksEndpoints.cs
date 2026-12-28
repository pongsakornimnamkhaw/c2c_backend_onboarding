using Onboarding.Application.Common;
using Onboarding.Application.Tasks;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Api.Endpoints;

public sealed record CompleteTaskRequest(string? CompanyEmail);
public sealed record SkipTaskRequest(string? Reason);
public sealed record ReadyForPickupRequest(DateTimeOffset? AppointmentAt, string? PickupLocation);
public sealed record BlockTaskRequest(string? Reason, int? WaitingOnTeamId, string? WaitingOnTeamCode);

public static class TasksEndpoints
{
    public static IEndpointRouteBuilder MapTasksEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/tasks").RequireSignedIn();

        group.MapGet("/", async (string? scope, string? status, DateOnly? dueBefore, TaskQueries tasks, CancellationToken ct) =>
            Results.Ok(await tasks.ListAsync(scope ?? TaskQueries.Mine, ParseStatus(status), dueBefore, ct)));

        group.MapPost("/{id:int}/start", async (int id, HandoverService handovers, CancellationToken ct) =>
            Result(await handovers.StartAsync(id, ct)));

        group.MapPost("/{id:int}/complete", async (int id, CompleteTaskRequest? req, HandoverService handovers, CancellationToken ct) =>
            Result(await handovers.CompleteAsync(id, req?.CompanyEmail, ct)));

        group.MapPost("/{id:int}/skip", async (int id, SkipTaskRequest? req, HandoverService handovers, CancellationToken ct) =>
            Result(await handovers.SkipAsync(id, req?.Reason, ct)));

        group.MapPost("/{id:int}/ready-for-pickup", async (int id, ReadyForPickupRequest req, HandoverService handovers, CancellationToken ct) =>
            Result(await handovers.ReadyForPickupAsync(id, req.AppointmentAt, req.PickupLocation, ct)));

        group.MapPost("/{id:int}/block", async (int id, BlockTaskRequest req, HandoverService handovers, CancellationToken ct) =>
            BlockResult(await handovers.BlockAsync(id, req.Reason, req.WaitingOnTeamId, req.WaitingOnTeamCode, ct)));

        group.MapPost("/{id:int}/unblock", async (int id, HandoverService handovers, CancellationToken ct) =>
            BlockResult(await handovers.UnblockAsync(id, ct)));

        return app;
    }

    private static IResult BlockResult(PlanTask task) => Results.Ok(new
    {
        task.Id,
        task.Status,
        Blocked = TaskSignals.Blocked(task.BlockedReason, task.BlockedWaitingTeam?.Name, task.BlockedAt),
    });

    private static IResult Result(PlanTask task) => Results.Ok(new { task.Id, task.Status });

    /// <summary>query string ใช้ snake_case เหมือน JSON เช่น ready_for_pickup</summary>
    private static PlanTaskStatus? ParseStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return null;
        var name = status.Replace("_", "", StringComparison.Ordinal);
        return Enum.GetValues<PlanTaskStatus>()
            .Cast<PlanTaskStatus?>()
            .FirstOrDefault(v => string.Equals(v.ToString(), name, StringComparison.OrdinalIgnoreCase))
            ?? throw Invalid.Field("status", "ไม่รู้จักสถานะงานนี้");
    }
}
