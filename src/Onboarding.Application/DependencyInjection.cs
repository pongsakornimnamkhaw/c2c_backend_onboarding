using Microsoft.Extensions.DependencyInjection;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Assistant;
using Onboarding.Application.Auditing;
using Onboarding.Application.Auth;
using Onboarding.Application.Dashboard;
using Onboarding.Application.Documents;
using Onboarding.Application.Integrations;
using Onboarding.Application.Notifications;
using Onboarding.Application.Outbox;
using Onboarding.Application.Plans;
using Onboarding.Application.Probation;
using Onboarding.Application.Pulse;
using Onboarding.Application.Security;
using Onboarding.Application.Support;
using Onboarding.Application.Tasks;
using Onboarding.Application.Templates;

namespace Onboarding.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // เรียงตามตัวอักษร A–Z เพื่อลด Merge Conflict ระหว่าง Dev A / Dev B (ตาม AGENTS.md)
        services.AddScoped<AssistantService>();
        services.AddScoped<AuditTrail>();
        services.AddScoped<BenefitRuleService>();
        services.AddScoped<DashboardQueries>();
        services.AddScoped<DocumentReviewService>();
        services.AddScoped<FaqService>();
        services.AddScoped<FirstDayInfoService>();
        services.AddScoped<HandoverService>();
        services.AddScoped(sp => new Lazy<INationalIdEncryptor>(sp.GetRequiredService<INationalIdEncryptor>));
        services.AddScoped<MagicLinkService>();
        services.AddScoped<ManpowerEventHandler>();
        services.AddScoped<MyPortalQueries>();
        services.AddScoped<NewHireIdentity>();
        services.AddScoped<NotificationService>();
        services.AddScoped<OutboxService>();
        services.AddScoped<PlanCancellation>();
        services.AddScoped<PlanGenerator>();
        services.AddScoped<PlanRescheduler>();
        services.AddScoped<PlanTaskEditor>();
        services.AddScoped<ProbationService>();
        services.AddScoped<ProgressReviewService>();
        services.AddScoped<PulseService>();
        services.AddScoped<ScopeAuthorizer>();
        services.AddScoped<SsoAccountLinker>();
        services.AddScoped<SupportRequestService>();
        services.AddScoped<TaskAccess>();
        services.AddScoped<TaskQueries>();
        services.AddScoped<TeamRoleService>();
        services.AddScoped<TemplateService>();
        return services;
    }
}
