namespace Onboarding.Api.Middleware;

/// <summary>ตรวจ X-Api-Key ของ /api/integrations/* (key แยกตามทิศทาง เก็บใน secret store) — ยังไม่ลงทะเบียนใน pipeline</summary>
public class ApiKeyAuth(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context) => next(context); // TODO: ตรวจ key ก่อนใช้งานจริง
}
