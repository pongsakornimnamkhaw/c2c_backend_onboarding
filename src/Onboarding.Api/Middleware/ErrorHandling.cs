namespace Onboarding.Api.Middleware;

/// <summary>แปลง exception เป็น ProblemDetails (400 ข้อความไทย / 403 / 409) — ยังไม่ลงทะเบียนใน pipeline</summary>
public class ErrorHandling(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context) => next(context); // TODO
}
