using System.Security.Claims;
using Onboarding.Application.Abstractions;

namespace Onboarding.Api.Security;

/// <summary>อ่านอีเมลผู้ใช้จาก claim ของ request (SSO / magic link session / DevAuth) · นอก request (worker) จะได้ null</summary>
public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public const string NewHireClaim = "new_hire_id";

    public int? NewHireSessionId
        => int.TryParse(accessor.HttpContext?.User.FindFirst(NewHireClaim)?.Value, System.Globalization.CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    public string? Email
    {
        get
        {
            var user = accessor.HttpContext?.User;
            return user?.FindFirstValue(ClaimTypes.Email) ?? user?.FindFirstValue("email");
        }
    }
}
