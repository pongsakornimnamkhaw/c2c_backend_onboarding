using Onboarding.Application.Abstractions;

namespace Onboarding.Api.Endpoints;

/// <summary>ยังไม่ล็อกอิน = 401 (ส่วนล็อกอินแล้วแต่ไม่มีสิทธิ์ = 403 จาก ScopeAuthorizer)</summary>
public static class SignedInFilter
{
    public static RouteGroupBuilder RequireSignedIn(this RouteGroupBuilder group)
        => group.AddEndpointFilter(async (context, next) =>
            context.HttpContext.RequestServices.GetRequiredService<ICurrentUser>().IsAuthenticated
                ? await next(context)
                : Results.Problem(title: "กรุณาเข้าสู่ระบบ", statusCode: StatusCodes.Status401Unauthorized));
}
