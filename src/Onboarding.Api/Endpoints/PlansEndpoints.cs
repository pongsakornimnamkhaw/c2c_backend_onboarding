using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auditing;
using Onboarding.Application.Plans;
using Onboarding.Application.Security;
using Onboarding.Application.Tasks;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;

namespace Onboarding.Api.Endpoints;

public sealed record UpdatePlanPeopleRequest(
    string? ManagerEmail,
    string? ManagerName,
    string? BuddyEmail,
    string? BuddyName,
    string? BuddyPosition);

public sealed record ReschedulePlanRequest(DateOnly NewStartDate);
public sealed record CancelPlanRequest(string Reason);

public static class PlansEndpoints
{
    public static IEndpointRouteBuilder MapPlansEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/plans");

        group.MapGet("/{id:int}", async (int id, IOnboardingDbContext db, ScopeAuthorizer auth, CancellationToken ct) =>
        {
            await auth.RequireCanViewPlanAsync(id, ct);

            var plan = await db.OnboardingPlans.AsNoTracking()
                .Where(p => p.Id == id)
                .Select(p => new
                {
                    p.Id,
                    p.Status,
                    p.ScopeId,
                    p.CheckedInAt,
                    p.ProbationDays,
                    p.ProbationDueDate,
                    Employee = new
                    {
                        p.NewHire.Id,
                        p.NewHire.ManpowerEmployeeId,
                        p.NewHire.FirstNameTh,
                        p.NewHire.LastNameTh,
                        p.NewHire.Department,
                        p.NewHire.Position,
                        p.NewHire.WorkLocation,
                        p.NewHire.StartDate,
                        p.NewHire.EmploymentType,
                    },
                    Manager = new { Email = p.ManagerEmail, Name = p.ManagerName },
                    Buddy = new { Email = p.BuddyEmail, Name = p.BuddyName, Position = p.BuddyPosition },
                    Tasks = p.Tasks.OrderBy(t => t.DueDate).ThenBy(t => t.Id).Select(t => new
                    {
                        t.Id,
                        t.TaskCode,
                        t.Title,
                        t.Description,
                        t.Stage,
                        t.Category,
                        t.AssigneeType,
                        t.AssigneeTeamId,
                        AssigneeTeamCode = t.AssigneeTeam != null ? t.AssigneeTeam.Code : null,
                        AssigneeTeamName = t.AssigneeTeam != null ? t.AssigneeTeam.Name : null,
                        t.AssigneeEmail,
                        t.DueDate,
                        t.DueDateOverridden,
                        t.IsMandatory,
                        t.IsBlocking,
                        t.AllowManagerEdit,
                        t.RequiresHandover,
                        t.RequiresUpload,
                        t.Status,
                        Blocked = TaskSignals.Blocked(
                            t.BlockedReason, t.BlockedWaitingTeam != null ? t.BlockedWaitingTeam.Name : null, t.BlockedAt),
                        Contact = TaskSignals.Contact(
                            t.AssigneeType,
                            t.AssigneeTeam != null ? t.AssigneeTeam.ContactName : null,
                            t.AssigneeTeam != null ? t.AssigneeTeam.ContactNote : null,
                            p.ManagerName, p.ManagerEmail, p.BuddyName, p.BuddyEmail),
                    }).ToList(),
                })
                .FirstOrDefaultAsync(ct)
                ?? throw new NotFoundException("ไม่พบแผน Onboarding");

            return Results.Ok(plan);
        });

        group.MapPatch("/{id:int}", async (
            int id,
            UpdatePlanPeopleRequest req,
            IOnboardingDbContext db,
            ScopeAuthorizer auth,
            AuditTrail audit,
            CancellationToken ct) =>
        {
            var plan = await db.OnboardingPlans.FirstOrDefaultAsync(p => p.Id == id, ct)
                ?? throw new NotFoundException("ไม่พบแผน Onboarding");

            var isHr = await auth.HasRoleAsync(Roles.Hr, plan.ScopeId, ct);
            var isManager = await auth.IsPlanManagerAsync(id, ct);
            if (!isHr && !isManager) throw new ForbiddenException();

            if (isHr)
            {
                if (req.ManagerEmail is not null) plan.ManagerEmail = req.ManagerEmail.Trim().ToLowerInvariant();
                if (req.ManagerName is not null) plan.ManagerName = req.ManagerName.Trim();
            }

            if (req.BuddyEmail is not null) plan.BuddyEmail = req.BuddyEmail.Trim().ToLowerInvariant();
            if (req.BuddyName is not null) plan.BuddyName = req.BuddyName.Trim();
            if (req.BuddyPosition is not null) plan.BuddyPosition = req.BuddyPosition.Trim();

            audit.Record("plan_people_updated", "onboarding_plans", plan.Id, after: new
            {
                plan.ManagerEmail,
                plan.ManagerName,
                plan.BuddyEmail,
                plan.BuddyName,
                plan.BuddyPosition,
            });
            await db.SaveChangesAsync(ct);

            return Results.Ok(new { plan.Id, plan.ManagerEmail, plan.ManagerName, plan.BuddyEmail, plan.BuddyName, plan.BuddyPosition });
        });

        group.MapPost("/{id:int}/tasks", async (int id, AddPlanTaskRequest req, PlanTaskEditor editor, CancellationToken ct) =>
        {
            var task = await editor.AddTaskAsync(id, req, ct);
            return Results.Created($"/api/plans/{id}/tasks/{task.Id}", new { task.Id, task.TaskCode, task.Title, task.DueDate, task.Status });
        });

        group.MapPatch("/{id:int}/tasks/{taskId:int}", async (int id, int taskId, UpdatePlanTaskRequest req, PlanTaskEditor editor, CancellationToken ct) =>
        {
            var task = await editor.UpdateTaskAsync(id, taskId, req, ct);
            return Results.Ok(new { task.Id, task.Title, task.DueDate, task.DueDateOverridden, task.Status });
        });

        group.MapDelete("/{id:int}/tasks/{taskId:int}", async (int id, int taskId, string reason, PlanTaskEditor editor, CancellationToken ct) =>
        {
            await editor.DeleteTaskAsync(id, taskId, reason, ct);
            return Results.NoContent();
        });

        group.MapPatch("/{id:int}/reschedule", async (
            int id,
            ReschedulePlanRequest req,
            IOnboardingDbContext db,
            ScopeAuthorizer auth,
            PlanRescheduler rescheduler,
            CancellationToken ct) =>
        {
            var plan = await db.OnboardingPlans.AsNoTracking()
                .Where(p => p.Id == id)
                .Select(p => new { p.NewHireId, p.ScopeId })
                .FirstOrDefaultAsync(ct)
                ?? throw new NotFoundException("ไม่พบแผน Onboarding");

            await auth.RequireHrScopeAsync(plan.ScopeId, ct);
            return Results.Ok(await rescheduler.RescheduleAsync(plan.NewHireId, req.NewStartDate, ct));
        });

        group.MapPost("/{id:int}/cancel", async (
            int id,
            CancelPlanRequest req,
            IOnboardingDbContext db,
            ScopeAuthorizer auth,
            PlanCancellation cancellation,
            CancellationToken ct) =>
        {
            var scopeId = await db.OnboardingPlans.AsNoTracking()
                .Where(p => p.Id == id)
                .Select(p => p.ScopeId)
                .FirstOrDefaultAsync(ct);

            if (scopeId is null && !await db.OnboardingPlans.AsNoTracking().AnyAsync(p => p.Id == id, ct))
                throw new NotFoundException("ไม่พบแผน Onboarding");

            await auth.RequireHrScopeAsync(scopeId, ct);
            await cancellation.CancelAsync(id, req.Reason, ct);
            return Results.NoContent();
        });

        group.MapPost("/{id:int}/regenerate", async (int id, PlanGenerator generator, CancellationToken ct) =>
        {
            var plan = await generator.RegenerateAsync(id, ct);
            return Results.Ok(new { plan.Id, plan.Status, TaskCount = plan.Tasks.Count });
        });

        return app;
    }
}
