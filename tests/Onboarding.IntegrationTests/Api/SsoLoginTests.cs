using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Onboarding.IntegrationTests.Seed;

namespace Onboarding.IntegrationTests.Api;

/// <summary>ล็อกอิน SSO ครบเส้นทางกับ Authentik ปลอมที่ออก id_token จริง</summary>
public class SsoLoginTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Web = "http://web.test";

    [Fact]
    public async Task Login_sends_the_browser_to_Authentik_with_the_frontend_callback_and_pkce()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        await using var sso = WithSso(app, new FakeAuthentik());

        var response = await Browser(sso).GetAsync("/api/auth/login");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith(FakeAuthentik.Issuer + "authorize", response.Headers.Location!.ToString());
        var query = Query(response.Headers.Location);
        Assert.Equal(Web + "/api/auth/callback", query["redirect_uri"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal("openid profile email", query["scope"]);
        Assert.False(query.ContainsKey("prompt"));

        var another = await Browser(sso).GetAsync("/api/auth/login?switchAccount=true");
        Assert.Equal("login", Query(another.Headers.Location!)["prompt"]);
    }

    [Fact]
    public async Task Staff_known_by_email_get_a_session_with_their_own_roles()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        await using var sso = WithSso(app, new FakeAuthentik());
        var browser = Browser(sso);

        Assert.Equal(Web, (await LoginAsync(browser, "HR.Demo@example.com")).ToString().TrimEnd('/'));

        var me = await browser.GetAsync("/api/auth/me").ReadJsonAsync();
        Assert.Equal(ApiFactory.Hr, me.GetProperty("email").GetString());
        Assert.Equal(2, me.GetProperty("hrScopes").GetArrayLength());
        Assert.Equal(200, await browser.GetAsync("/api/hr/new-hires").StatusAsync());
    }

    [Fact]
    public async Task Team_member_does_not_get_hr_access()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        await using var sso = WithSso(app, new FakeAuthentik());
        var browser = Browser(sso);
        await LoginAsync(browser, ApiFactory.It);

        Assert.Equal(200, await browser.GetAsync("/api/tasks?scope=team").StatusAsync());
        Assert.Equal(403, await browser.GetAsync("/api/hr/teams").StatusAsync());
    }

    [Fact]
    public async Task Email_unknown_to_the_system_gets_no_session()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        await using var sso = WithSso(app, new FakeAuthentik());
        var browser = Browser(sso);

        Assert.Equal(Web + "/?sso=no-access", (await LoginAsync(browser, "stranger@example.com")).ToString());
        Assert.Equal(401, await browser.GetAsync("/api/auth/me").StatusAsync());
    }

    [Fact]
    public async Task Callback_without_a_login_started_here_is_refused()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        await using var sso = WithSso(app, new FakeAuthentik());

        var response = await Browser(sso).GetAsync("/api/auth/callback?code=stolen&state=forged");

        Assert.Equal(Web + "/?sso=failed", response.Headers.Location!.ToString());
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Sso_session_cannot_be_used_from_another_site()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        await using var sso = WithSso(app, new FakeAuthentik());
        var browser = Browser(sso);
        await LoginAsync(browser, ApiFactory.It);
        var taskId = await app.TaskIdAsync("ACCOUNT_SSO");

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/tasks/{taskId}/start") { Content = JsonContent.Create(new { }) };
        request.Headers.Add("Origin", "https://evil.test");

        Assert.Equal(403, await browser.SendAsync(request).StatusAsync());
        Assert.Equal(200, await browser.PostAsJsonAsync($"/api/tasks/{taskId}/start", new { }).StatusAsync());
    }

    [Fact]
    public async Task Sso_logout_ends_both_our_session_and_Authentik()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        await using var sso = WithSso(app, new FakeAuthentik());
        var browser = Browser(sso);
        await LoginAsync(browser, ApiFactory.Hr);

        var response = await browser.GetAsync("/api/auth/sso-logout");

        Assert.StartsWith(FakeAuthentik.Issuer + "end-session", response.Headers.Location!.ToString());
        var query = Query(response.Headers.Location);
        Assert.Equal(Web + "/api/auth/signed-out", query["post_logout_redirect_uri"]);
        Assert.NotEmpty(query["id_token_hint"]);   // ไม่มี Authentik จะไม่ยอมพากลับ
        Assert.Equal(401, await browser.GetAsync("/api/auth/me").StatusAsync());

        var back = await browser.GetAsync("/api/auth/signed-out?state=" + Uri.EscapeDataString(query["state"]));
        Assert.Equal(Web, back.Headers.Location!.ToString().TrimEnd('/'));
    }

    [Fact]
    public async Task Login_returns_to_the_frontend_when_Authentik_is_down()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        await using var sso = app.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("App:FrontendBaseUrl", Web);
            builder.UseSetting("Auth:Sso:Authority", "http://127.0.0.1:1/");
            builder.UseSetting("Auth:Sso:ClientId", FakeAuthentik.ClientId);
        });

        var response = await Browser(sso).GetAsync("/api/auth/login");

        Assert.Equal(Web + "/?sso=failed", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Login_is_not_found_when_sso_is_not_configured()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);

        Assert.Equal(404, await app.CreateClient().GetAsync("/api/auth/login").StatusAsync());
    }

    private static WebApplicationFactory<Program> WithSso(ApiFactory app, FakeAuthentik authentik) => app.WithWebHostBuilder(builder =>
    {
        builder.UseSetting("App:FrontendBaseUrl", Web);
        builder.UseSetting("Auth:Sso:Authority", FakeAuthentik.Issuer);
        builder.UseSetting("Auth:Sso:ClientId", FakeAuthentik.ClientId);
        builder.UseSetting("Auth:Sso:ClientSecret", "test-secret");
        builder.ConfigureTestServices(services => services.Configure<OpenIdConnectOptions>(
            OpenIdConnectDefaults.AuthenticationScheme, o =>
            {
                o.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(authentik.Configuration);
                o.Backchannel = new HttpClient(authentik);
            }));
    });

    private static HttpClient Browser(WebApplicationFactory<Program> app)
        => app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>กดเข้าสู่ระบบ → ล็อกอินที่ Authentik → กลับมาที่ callback · คืนหน้าที่ถูกพาไปต่อ</summary>
    private static async Task<Uri> LoginAsync(HttpClient browser, string email)
    {
        var query = Query((await browser.GetAsync("/api/auth/login")).Headers.Location!);
        var code = FakeAuthentik.CodeFor(email, query["nonce"]);
        var callback = await browser.GetAsync(
            $"/api/auth/callback?code={Uri.EscapeDataString(code)}&state={Uri.EscapeDataString(query["state"])}");
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        return callback.Headers.Location!;
    }

    private static Dictionary<string, string> Query(Uri uri)
        => QueryHelpers.ParseQuery(uri.Query).ToDictionary(x => x.Key, x => x.Value.ToString());

    private sealed class FakeAuthentik : HttpMessageHandler
    {
        public const string Issuer = "https://authentik.test/application/o/onboarding/";
        public const string ClientId = "onboarding-test";

        private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "test" };

        public OpenIdConnectConfiguration Configuration
        {
            get
            {
                var configuration = new OpenIdConnectConfiguration
                {
                    Issuer = Issuer,
                    AuthorizationEndpoint = Issuer + "authorize",
                    TokenEndpoint = Issuer + "token",
                    EndSessionEndpoint = Issuer + "end-session",
                };
                configuration.SigningKeys.Add(_key);
                return configuration;
            }
        }

        /// <summary>code ปลอมพกอีเมลกับ nonce ไว้ในตัว จึงไม่ต้องเก็บสถานะ</summary>
        public static string CodeFor(string email, string nonce) => $"{email}|{nonce}";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
            Assert.Equal(Web + "/api/auth/callback", form["redirect_uri"].ToString());
            Assert.False(string.IsNullOrEmpty(form["code_verifier"]));
            var code = form["code"].ToString().Split('|', 2);

            var idToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = Issuer,
                Audience = ClientId,
                Subject = new ClaimsIdentity([new Claim("sub", "sub-" + code[0]), new Claim("email", code[0]), new Claim("nonce", code[1])]),
                SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { access_token = "unused", token_type = "Bearer", id_token = idToken }),
            };
        }
    }
}
