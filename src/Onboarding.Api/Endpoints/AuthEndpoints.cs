using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Onboarding.Api.Security;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auth;
using Onboarding.Application.Common;
using Onboarding.Domain.Common;

namespace Onboarding.Api.Endpoints;

public sealed record MagicLinkRequest(string? Email);
public sealed record MagicLinkVerifyRequest(string? Token);

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth");

        // ตอบ 202 เสมอ ไม่บอกว่าอีเมลมีในระบบหรือไม่
        group.MapPost("/magic-link/request", async (MagicLinkRequest req, MagicLinkService links, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.Email)) throw Invalid.Field("email", "กรุณาระบุอีเมล");
            await links.RequestAsync(req.Email, ct);
            return Results.Accepted();
        });

        group.MapPost("/magic-link/verify", async (MagicLinkVerifyRequest req, MagicLinkService links, HttpContext context, CancellationToken ct) =>
        {
            var session = await links.VerifyAsync(req.Token ?? "", ct);
            if (session is null)
                return Results.Problem(title: "ลิงก์ใช้ไม่ได้", detail: "ลิงก์หมดอายุหรือถูกใช้ไปแล้ว กรุณาขอลิงก์ใหม่",
                    statusCode: StatusCodes.Status401Unauthorized);

            await context.SignInNewHireAsync(session);
            return Results.Ok(new { session.ExpiresAt, session.PdpaAccepted });
        });

        group.MapPost("/logout", async (HttpContext context) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        });

        // พนักงานภายใน: เบราว์เซอร์เปิด /login ตรง ๆ (ไม่ใช่ fetch) แล้วถูกพาไป Authentik และกลับมาที่ /callback
        // ?switchAccount=true = ถามรหัสใหม่แม้ Authentik ยังจำบัญชีเดิม
        group.MapGet("/login", async (bool? switchAccount, HttpContext context, IOptions<SsoOptions> sso, IOptions<AppOptions> web, ILogger<SsoOptions> logger) =>
        {
            if (!sso.Value.Enabled)
                return Results.Problem(title: "ยังไม่ได้เปิดใช้ SSO", detail: "ผู้ดูแลระบบต้องตั้งค่า Auth:Sso ก่อน",
                    statusCode: StatusCodes.Status404NotFound);
            try
            {
                await context.ChallengeAsync(SsoLogin.Scheme, new OpenIdConnectChallengeProperties
                {
                    RedirectUri = web.Value.FrontendBaseUrl,
                    Prompt = switchAccount == true ? "login" : null,
                });
                return Results.Empty;
            }
            catch (InvalidOperationException ex)
            {
                // ติดต่อ Authentik ไม่ได้: ผู้ใช้เปิดหน้านี้ตรง ๆ จึงพากลับหน้าแรกแทน JSON error
                logger.LogError("เริ่มเข้าสู่ระบบผ่าน SSO ไม่ได้ ตรวจ Auth:Sso:Authority: {ErrorType}", (ex.InnerException ?? ex).GetType().Name);
                return Results.Redirect(web.Value.FrontendBaseUrl.TrimEnd('/') + "/?sso=failed");
            }
        });

        // ออกจากระบบทั้ง cookie ของเราและ Authentik · magic link ไม่เกี่ยวกับ Authentik จึงลบแค่ cookie
        group.MapGet("/sso-logout", (HttpContext context, IOptions<SsoOptions> sso, IOptions<AppOptions> web) =>
        {
            var properties = new AuthenticationProperties { RedirectUri = web.Value.FrontendBaseUrl };
            var viaSso = sso.Value.Enabled && context.User.HasClaim(c => c.Type == SsoLogin.SubjectClaim);
            return Results.SignOut(properties, viaSso
                ? [CookieAuthenticationDefaults.AuthenticationScheme, SsoLogin.Scheme]
                : [CookieAuthenticationDefaults.AuthenticationScheme]);
        });

        // ให้ frontend รู้ว่าผู้ใช้เป็นใครเพื่อเลือกหน้าจอ
        app.MapGroup("/api/auth").RequireSignedIn().MapGet("/me", async (ICurrentUser user, SsoAccountLinker linker, CancellationToken ct) =>
        {
            if (user.NewHireSessionId is { } id)
                return Results.Ok(new UserIdentity(user.Email!, [], false, [], false, false, id));

            return Results.Ok(await linker.ResolveAsync(user.Email!, null, ct)
                ?? throw new ForbiddenException("อีเมลนี้ไม่มีสิทธิ์ใช้ระบบ"));
        });

        return app;
    }
}
