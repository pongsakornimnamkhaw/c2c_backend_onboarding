namespace Onboarding.Api.Middleware;

/// <summary>เก็บอีเมลผู้ดำเนินการของ request ให้ชั้นล่างเขียน audit_logs (actor_email) — ยังไม่ลงทะเบียนใน pipeline</summary>
public class AuditContext(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context) => next(context); // TODO
}
