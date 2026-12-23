using Microsoft.Extensions.DependencyInjection;
using Onboarding.Application.Auditing;
using Onboarding.Application.Integrations;
using Onboarding.Application.Outbox;
using Onboarding.Application.Plans;
using Onboarding.Application.Security;
using Onboarding.Application.Templates;

namespace Onboarding.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // เรียงตามตัวอักษร A–Z เพื่อลด Merge Conflict ระหว่าง Dev A / Dev B (ตาม AGENTS.md)
        services.AddScoped<AuditTrail>();
        services.AddScoped<BenefitRuleService>();
        services.AddScoped<FirstDayInfoService>();
        services.AddScoped<ManpowerEventHandler>();
        services.AddScoped<OutboxService>();
        services.AddScoped<PlanCancellation>();
        services.AddScoped<PlanGenerator>();
        services.AddScoped<PlanRescheduler>();
        services.AddScoped<PlanTaskEditor>();
        services.AddScoped<ScopeAuthorizer>();
        services.AddScoped<TeamRoleService>();
        services.AddScoped<TemplateService>();
        return services;
    }
}
