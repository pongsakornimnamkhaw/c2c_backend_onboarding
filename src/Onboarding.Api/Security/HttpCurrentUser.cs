using System.Security.Claims;
using Onboarding.Application.Abstractions;

namespace Onboarding.Api.Security;

/// <summary>อ่านอีเมลผู้ใช้จาก claim ของ request (SSO / magic link session / DevAuth) · นอก request (worker) จะได้ null</summary>
public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public string? Email
    {
        get
        {
            var user = accessor.HttpContext?.User;
            return user?.FindFirstValue(ClaimTypes.Email) ?? user?.FindFirstValue("email");
        }
    }
}
