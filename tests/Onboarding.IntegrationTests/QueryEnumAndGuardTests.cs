using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Onboarding.Api.Endpoints;
using Onboarding.Api.Middleware;
using Onboarding.Api.Security;
using Onboarding.Domain.Common;
using Onboarding.Domain.Enums;

namespace Onboarding.IntegrationTests;

/// <summary>ทดสอบ QueryEnum, SessionGuard (Magic Link + CSRF) และ ErrorHandling (ProblemDetails) โดยไม่ต้องเปิด Docker</summary>
public class QueryEnumTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("open", SupportRequestStatus.Open)]
    [InlineData("in_progress", SupportRequestStatus.InProgress)]
    [InlineData("IN_PROGRESS", SupportRequestStatus.InProgress)]
    [InlineData("resolved", SupportRequestStatus.Resolved)]
    public void Parses_valid_support_request_status_query_values(string? raw, SupportRequestStatus? expected)
        => Assert.Equal(expected, QueryEnum.Parse<SupportRequestStatus>("status", raw));

    [Theory]
    [InlineData("day1", PulseMoment.Day1)]
    [InlineData("day7", PulseMoment.Day7)]
    [InlineData("day30", PulseMoment.Day30)]
    [InlineData("day45", PulseMoment.Day45)]
    [InlineData("day90", PulseMoment.Day90)]
    public void Parses_valid_pulse_moment_query_values(string raw, PulseMoment expected)
        => Assert.Equal(expected, QueryEnum.Parse<PulseMoment>("moment", raw));

    [Theory]
    [InlineData("closed")]
    [InlineData("2")]
    [InlineData("in-progress")]
    [InlineData("open; DROP TABLE support_requests")]
    public void Rejects_invalid_support_status_values_with_validation_exception(string raw)
        => Assert.Throws<ValidationException>(() => QueryEnum.Parse<SupportRequestStatus>("status", raw));

    [Theory]
    [InlineData("day2")]
    [InlineData("99")]
    [InlineData("day_7")]
    public void Rejects_invalid_pulse_moment_values_with_validation_exception(string raw)
        => Assert.Throws<ValidationException>(() => QueryEnum.Parse<PulseMoment>("moment", raw));

    [Theory]
    [InlineData("/api/hr/faqs")]
    [InlineData("/api/hr/pulse")]
    [InlineData("/api/support-requests")]
    [InlineData("/api/support-requests/1/start")]
    [InlineData("/api/support-requests/1/resolve")]
    public async Task SessionGuard_blocks_magic_link_new_hire_from_staff_and_hr_bea_endpoints(string path)
    {
        var nextCalled = false;
        var guard = BuildSessionGuard(_ => { nextCalled = true; return Task.CompletedTask; });

        var ctx = new DefaultHttpContext();
        ctx.Request.Method = HttpMethods.Get;
        ctx.Request.Path = path;
        ctx.Response.Body = new MemoryStream();
        ctx.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(HttpCurrentUser.NewHireClaim, "10"), new Claim(ClaimTypes.Email, "new@personal.test")],
            CookieAuthenticationDefaults.AuthenticationScheme));

        await guard.InvokeAsync(ctx);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status403Forbidden, ctx.Response.StatusCode);
    }

    [Theory]
    [InlineData("/api/me/assistant/ask")]
    [InlineData("/api/me/support-requests")]
    [InlineData("/api/me/pulse")]
    public async Task SessionGuard_allows_magic_link_new_hire_on_me_bea_endpoints(string path)
    {
        var nextCalled = false;
        var guard = BuildSessionGuard(_ => { nextCalled = true; return Task.CompletedTask; });

        var ctx = new DefaultHttpContext();
        ctx.Request.Method = HttpMethods.Post;
        ctx.Request.Scheme = "http";
        ctx.Request.Host = new HostString("localhost:5000");
        ctx.Request.Headers.Origin = "http://localhost:3000";
        ctx.Request.Path = path;
        ctx.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(HttpCurrentUser.NewHireClaim, "10")],
            CookieAuthenticationDefaults.AuthenticationScheme));

        await guard.InvokeAsync(ctx);

        Assert.True(nextCalled);
    }

    [Fact]
    public async Task SessionGuard_blocks_cross_origin_csrf_on_cookie_authenticated_post()
    {
        var nextCalled = false;
        var guard = BuildSessionGuard(_ => { nextCalled = true; return Task.CompletedTask; });

        var ctx = new DefaultHttpContext();
        ctx.Request.Method = HttpMethods.Post;
        ctx.Request.Scheme = "http";
        ctx.Request.Host = new HostString("localhost:5000");
        ctx.Request.Headers.Origin = "https://evil.attacker.example";
        ctx.Request.Path = "/api/me/pulse";
        ctx.Response.Body = new MemoryStream();
        ctx.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(HttpCurrentUser.NewHireClaim, "10")],
            CookieAuthenticationDefaults.AuthenticationScheme));

        await guard.InvokeAsync(ctx);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status403Forbidden, ctx.Response.StatusCode);
    }

    [Fact]
    public async Task ErrorHandling_maps_conflict_to_409_domain_to_422_and_hides_unhandled_stack_trace()
    {
        async Task<(int Status, string Body)> InvokeAsync(Exception toThrow)
        {
            var mw = new ErrorHandling(_ => throw toThrow, NullLogger<ErrorHandling>.Instance);
            var ctx = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
            await mw.InvokeAsync(ctx);
            ctx.Response.Body.Position = 0;
            using var reader = new StreamReader(ctx.Response.Body);
            return (ctx.Response.StatusCode, await reader.ReadToEndAsync());
        }

        var (s409, _) = await InvokeAsync(new ConflictException("ซ้ำ"));
        Assert.Equal(StatusCodes.Status409Conflict, s409);

        var (s422, _) = await InvokeAsync(new DomainException("ผิดกติกา"));
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, s422);

        var (s500, body500) = await InvokeAsync(new InvalidOperationException("SECRET_DB_CONNECTION_STRING_LEAK"));
        Assert.Equal(StatusCodes.Status500InternalServerError, s500);
        Assert.DoesNotContain("SECRET_DB_CONNECTION_STRING_LEAK", body500);
    }

    private static SessionGuard BuildSessionGuard(RequestDelegate next)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Cors:AllowedOrigins:0"] = "http://localhost:3000" })
            .Build();
        return new SessionGuard(next, config);
    }
}
