using System.Security.Claims;

namespace Onboarding.Api.Middleware;

/// <summary>
/// ล็อกอินจำลองสำหรับพัฒนา: ส่ง header X-Dev-User: someone@example.com แล้วถือว่าเป็นคนนั้น (ไม่ตรวจรหัสผ่านใด ๆ)
/// อันตรายถ้าหลุดไป Production จึงเปิดได้ก็ต่อเมื่อ DevAuth:Enabled=true และ environment = Development เท่านั้น
/// ถ้าเปิดไว้นอก Development แอปจะไม่ยอมสตาร์ต (ดู <see cref="DevAuthExtensions.UseDevAuthWhenEnabled"/>)
/// </summary>
public sealed class DevAuth(RequestDelegate next)
{
    public const string Header = "X-Dev-User";

    public Task InvokeAsync(HttpContext context)
    {
        var email = context.Request.Headers[Header].ToString();
        if (!string.IsNullOrWhiteSpace(email))
        {
            context.User = new ClaimsPrincipal(
                new ClaimsIdentity([new Claim(ClaimTypes.Email, email.Trim())], authenticationType: "DevAuth"));
        }
        return next(context);
    }
}

public static class DevAuthExtensions
{
    public static WebApplication UseDevAuthWhenEnabled(this WebApplication app)
    {
        if (!app.Configuration.GetValue<bool>("DevAuth:Enabled")) return app;

        if (!app.Environment.IsDevelopment())
            throw new InvalidOperationException(
                $"DevAuth:Enabled เปิดได้เฉพาะ Development (ตอนนี้เป็น {app.Environment.EnvironmentName}) — ปิดค่านี้ก่อนรัน");

        app.Logger.LogWarning("DevAuth เปิดอยู่: ใครก็ปลอมตัวด้วย header {Header} ได้ ใช้เฉพาะเครื่อง dev", DevAuth.Header);
        app.UseMiddleware<DevAuth>();
        return app;
    }
}
