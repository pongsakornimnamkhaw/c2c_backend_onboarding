using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Onboarding.Api.Security;

namespace Onboarding.Api.Middleware;

/// <summary>
/// 1) session จาก magic link เข้าได้เฉพาะ endpoint ของน้องใหม่ — อีเมลส่วนตัวต้องไม่ได้สิทธิ์พนักงาน
/// 2) กัน CSRF: คำสั่งที่เปลี่ยนข้อมูลด้วย cookie ต้องมาจาก origin ที่อนุญาต
/// </summary>
public sealed partial class SessionGuard(RequestDelegate next, IConfiguration configuration)
{
    [GeneratedRegex(@"^/(health|api/auth/.*|api/me/.*|api/tasks/\d+/(start|complete|block|unblock)|api/documents/\d+/download-url)$",
        RegexOptions.IgnoreCase)]
    private static partial Regex NewHirePaths();

    private readonly string[] _origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];

    public Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;

        if (context.User.HasClaim(c => c.Type == HttpCurrentUser.NewHireClaim)
            && !NewHirePaths().IsMatch(request.Path.Value ?? ""))
            return RefuseAsync(context, "session ของพนักงานใหม่ใช้ได้เฉพาะข้อมูลของตนเอง");

        var fromCookie = context.User.Identity?.AuthenticationType == CookieAuthenticationDefaults.AuthenticationScheme;
        var origin = request.Headers.Origin.ToString();
        if (fromCookie && origin.Length > 0
            && !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) && !HttpMethods.IsOptions(request.Method)
            && !string.Equals(origin, $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase)
            && !_origins.Contains(origin, StringComparer.OrdinalIgnoreCase))
            return RefuseAsync(context, "คำขอมาจากแหล่งที่ไม่อนุญาต");

        return next(context);
    }

    private static Task RefuseAsync(HttpContext context, string detail)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = StatusCodes.Status403Forbidden,
            Title = "ไม่มีสิทธิ์เข้าถึง",
            Detail = detail,
        });
    }
}
