using Microsoft.Extensions.DependencyInjection;
using Onboarding.Application.Auditing;
using Onboarding.Application.Outbox;

namespace Onboarding.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<AuditTrail>();
        services.AddScoped<OutboxService>();
        // TODO: ลงทะเบียน service อื่นเมื่อ implement (PlanGenerator, HandoverService, ...) และ validators ของ FluentValidation
        return services;
    }
}
