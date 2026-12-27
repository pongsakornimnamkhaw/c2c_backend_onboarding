using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Onboarding.Application.Auth;

namespace Onboarding.Api.Security;

/// <summary>
/// cookie HttpOnly ใช้ร่วมกันสองแบบ
/// - น้องใหม่หลังกด magic link: อายุ 7 วัน มี claim new_hire_id และถูกเพิกถอนทันทีเมื่อยกเลิกแผน
/// - ผู้ใช้ SSO (ดู <see cref="SsoLogin"/>): ไม่มี new_hire_id สิทธิ์ตรวจจากฐานข้อมูลทุกคำขอ
/// </summary>
public static class SessionCookie
{
    public static IServiceCollection AddSessionCookie(this IServiceCollection services)
    {
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
        {
            o.Cookie.Name = "onboarding_session";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            o.SlidingExpiration = false;
            o.Events.OnValidatePrincipal = async context =>
            {
                var claim = context.Principal?.FindFirstValue(HttpCurrentUser.NewHireClaim);
                if (claim is null) return;   // เข้าด้วย SSO
                var links = context.HttpContext.RequestServices.GetRequiredService<MagicLinkService>();
                if (!int.TryParse(claim, CultureInfo.InvariantCulture, out var id)
                    || !await links.IsSessionActiveAsync(id, context.HttpContext.RequestAborted))
                    context.RejectPrincipal();
            };
        });
        return services;
    }

    public static Task SignInNewHireAsync(this HttpContext context, MagicLinkSession session)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Email, session.Email),
            new Claim(HttpCurrentUser.NewHireClaim, session.NewHireId.ToString(CultureInfo.InvariantCulture)),
        ], CookieAuthenticationDefaults.AuthenticationScheme);

        return context.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = session.ExpiresAt });
    }
}
