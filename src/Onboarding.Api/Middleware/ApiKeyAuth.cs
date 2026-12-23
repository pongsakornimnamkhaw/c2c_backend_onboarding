using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;

namespace Onboarding.Api.Middleware;

/// <summary>ตรวจ X-Api-Key ของ /api/integrations/* ด้วย FixedTimeEquals กัน Timing Attack</summary>
public sealed class ApiKeyAuth(RequestDelegate next, IConfiguration configuration)
{
    public const string HeaderName = "X-Api-Key";

    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments("/api/integrations"))
        {
            await next(context);
            return;
        }

        var expectedKey = configuration["Integrations:InboundApiKey"];
        if (string.IsNullOrWhiteSpace(expectedKey) ||
            !context.Request.Headers.TryGetValue(HeaderName, out var provided) ||
            !FixedEquals(provided.ToString(), expectedKey))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "ยืนยันตัวตนไม่ผ่าน",
                Detail = "X-Api-Key ไม่ถูกต้องหรือไม่ได้ระบุ",
            });
            return;
        }

        await next(context);
    }

    private static bool FixedEquals(string a, string b)
    {
        var aBytes = Encoding.UTF8.GetBytes(a);
        var bBytes = Encoding.UTF8.GetBytes(b);
        return aBytes.Length == bBytes.Length && CryptographicOperations.FixedTimeEquals(aBytes, bBytes);
    }
}
