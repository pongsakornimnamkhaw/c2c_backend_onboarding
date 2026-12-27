using Onboarding.Application.Abstractions;
using Serilog.Context;

namespace Onboarding.Api.Middleware;

/// <summary>เก็บอีเมลผู้ดำเนินการของ request ลง LogContext และ HttpContext.Items เพื่อการตรวจสอบย้อนหลัง</summary>
public sealed class AuditContext(RequestDelegate next)
{
    public const string ActorItemKey = "AuditActorEmail";

    public Task InvokeAsync(HttpContext context, ICurrentUser currentUser)
    {
        var actor = context.Request.Path.StartsWithSegments("/api/integrations")
            ? "integration:manpower"
            : currentUser.ActorEmail;

        context.Items[ActorItemKey] = actor;

        using (LogContext.PushProperty("ActorEmail", actor))
        {
            return next(context);
        }
    }
}
