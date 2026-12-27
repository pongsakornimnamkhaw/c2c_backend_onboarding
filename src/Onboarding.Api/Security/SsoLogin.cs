using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Onboarding.Application.Auth;
using Onboarding.Application.Common;

namespace Onboarding.Api.Security;

/// <summary>ค่าของ Authentik (section "Auth:Sso") · ไม่ตั้ง Authority = ปิด SSO</summary>
public sealed class SsoOptions
{
    /// <summary>issuer ของ provider เช่น https://sso.example.com/application/o/onboarding/</summary>
    public string Authority { get; set; } = "";
    public string ClientId { get; set; } = "";
    /// <summary>ความลับ: ตั้งผ่าน user-secrets หรือ environment variable เท่านั้น</summary>
    public string ClientSecret { get; set; } = "";
    public int SessionHours { get; set; } = 8;

    public bool Enabled => !string.IsNullOrWhiteSpace(Authority);
}

/// <summary>
/// ล็อกอินพนักงานผ่าน Authentik (OIDC authorization code + PKCE) แล้วออก cookie ของเราเอง
/// เบราว์เซอร์คุยกับ API ผ่านโดเมนของ frontend (rewrites) ที่อยู่ callback จึงต้องเป็นของ frontend ไม่ใช่ของ API
/// </summary>
public static class SsoLogin
{
    public const string Scheme = OpenIdConnectDefaults.AuthenticationScheme;
    public const string CallbackPath = "/api/auth/callback";
    public const string SignedOutPath = "/api/auth/signed-out";
    public const string SubjectClaim = "sub";

    public static IServiceCollection AddSsoLogin(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.Configure<SsoOptions>(configuration.GetSection("Auth:Sso"));
        var sso = configuration.GetSection("Auth:Sso").Get<SsoOptions>() ?? new SsoOptions();
        if (!sso.Enabled) return services;

        services.AddAuthentication().AddOpenIdConnect(Scheme, o =>
        {
            o.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            o.Authority = sso.Authority;
            o.ClientId = sso.ClientId;
            o.ClientSecret = sso.ClientSecret;
            o.RequireHttpsMetadata = !environment.IsDevelopment();
            o.ResponseType = OpenIdConnectResponseType.Code;
            o.ResponseMode = OpenIdConnectResponseMode.Query;
            o.CallbackPath = CallbackPath;
            o.SignedOutCallbackPath = SignedOutPath;
            o.Scope.Add("email");   // openid และ profile มีให้แล้ว
            o.MapInboundClaims = false;

            // callback แบบ query เป็นการเปิดหน้าปกติ Lax จึงพอ และใช้กับ http://localhost ได้ (None บังคับ https)
            o.CorrelationCookie.SameSite = SameSiteMode.Lax;
            o.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            o.NonceCookie.SameSite = SameSiteMode.Lax;
            o.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;

            o.Events.OnRedirectToIdentityProvider = context =>
            {
                context.ProtocolMessage.RedirectUri = Web(context.HttpContext) + CallbackPath;
                return Task.CompletedTask;
            };
            o.Events.OnRedirectToIdentityProviderForSignOut = context =>
            {
                context.ProtocolMessage.PostLogoutRedirectUri = Web(context.HttpContext) + SignedOutPath;
                return Task.CompletedTask;
            };
            o.Events.OnTokenValidated = SignInAsync;
            o.Events.OnRemoteFailure = context =>
            {
                // ไม่ log ข้อความของ exception เพราะอาจมีข้อมูลจาก token
                Log(context.HttpContext).LogWarning("เข้าสู่ระบบผ่าน SSO ไม่สำเร็จ: {ErrorType}", context.Failure?.GetType().Name);
                context.Response.Redirect(Web(context.HttpContext) + "/?sso=failed");
                context.HandleResponse();
                return Task.CompletedTask;
            };
        });
        return services;
    }

    /// <summary>ผ่าน Authentik แล้วยังต้องรู้จักในระบบเราด้วย (สเปกหัวข้อ 14) ไม่งั้นไม่ออก cookie ให้</summary>
    private static async Task SignInAsync(TokenValidatedContext context)
    {
        var email = context.Principal?.FindFirstValue("email");
        var subject = context.Principal?.FindFirstValue(SubjectClaim);
        var services = context.HttpContext.RequestServices;
        var user = string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(subject)
            ? null
            : await services.GetRequiredService<SsoAccountLinker>().ResolveAsync(email, subject, context.HttpContext.RequestAborted);
        if (user is null)
        {
            context.Response.Redirect(Web(context.HttpContext) + "/?sso=no-access");
            context.HandleResponse();
            return;
        }

        // เก็บเท่าที่ใช้ และใช้ scheme ของ cookie เป็นชนิด identity เพื่อให้ SessionGuard ตรวจ CSRF ด้วย
        context.Principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Email, user.Email), new Claim(SubjectClaim, subject!)],
            CookieAuthenticationDefaults.AuthenticationScheme));
        var hours = services.GetRequiredService<IOptions<SsoOptions>>().Value.SessionHours;
        context.Properties!.ExpiresUtc = services.GetRequiredService<TimeProvider>().GetUtcNow().AddHours(hours);
        // Authentik ต้องการ id_token ตอนออกจากระบบ (id_token_hint) จึงเก็บใบเดียว ไม่เก็บ access token
        context.Properties.StoreTokens([new AuthenticationToken
        {
            Name = OpenIdConnectParameterNames.IdToken,
            Value = context.TokenEndpointResponse!.IdToken,
        }]);
    }

    private static string Web(HttpContext context)
        => context.RequestServices.GetRequiredService<IOptions<AppOptions>>().Value.FrontendBaseUrl.TrimEnd('/');

    private static ILogger Log(HttpContext context)
        => context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(SsoLogin));
}
