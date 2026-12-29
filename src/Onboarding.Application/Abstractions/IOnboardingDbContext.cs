using Microsoft.EntityFrameworkCore;
using Onboarding.Domain.Entities;

namespace Onboarding.Application.Abstractions;

/// <summary>
/// ทางเข้าฐานข้อมูลของชั้น Application — Infrastructure (OnboardingDbContext) เป็นผู้ implement
/// ใช้ DbContext ตรง ๆ แทน repository เพราะ EF Core เป็น unit of work อยู่แล้ว
/// </summary>
public interface IOnboardingDbContext
{
    DbSet<NewHire> NewHires { get; }
    DbSet<OnboardingPlan> OnboardingPlans { get; }
    DbSet<PlanTask> PlanTasks { get; }
    DbSet<OnboardingTemplate> OnboardingTemplates { get; }
    DbSet<TemplateTask> TemplateTasks { get; }
    DbSet<TemplateTaskRule> TemplateTaskRules { get; }
    DbSet<InboundEvent> InboundEvents { get; }
    DbSet<UserRole> UserRoles { get; }
    DbSet<Team> Teams { get; }
    DbSet<TeamMember> TeamMembers { get; }
    DbSet<BenefitRule> BenefitRules { get; }
    DbSet<FirstDayInfo> FirstDayInfos { get; }
    DbSet<Document> Documents { get; }
    DbSet<Handover> Handovers { get; }
    DbSet<ProbationEvaluation> ProbationEvaluations { get; }
    DbSet<ProgressReview> ProgressReviews { get; }
    DbSet<MagicLinkToken> MagicLinkTokens { get; }
    DbSet<OutboxMessage> OutboxMessages { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<FaqEntry> FaqEntries { get; }
    DbSet<SupportRequest> SupportRequests { get; }
    DbSet<PulseResponse> PulseResponses { get; }

    Task<int> SaveChangesAsync(CancellationToken ct = default);
}
