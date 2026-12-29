using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Onboarding.Application.Abstractions;
using Onboarding.Domain.Entities;

namespace Onboarding.Infrastructure.Persistence;

public class OnboardingDbContext(DbContextOptions<OnboardingDbContext> options)
    : DbContext(options), IOnboardingDbContext
{
    public DbSet<NewHire> NewHires => Set<NewHire>();
    public DbSet<OnboardingPlan> OnboardingPlans => Set<OnboardingPlan>();
    public DbSet<PlanTask> PlanTasks => Set<PlanTask>();
    public DbSet<OnboardingTemplate> OnboardingTemplates => Set<OnboardingTemplate>();
    public DbSet<TemplateTask> TemplateTasks => Set<TemplateTask>();
    public DbSet<TemplateTaskRule> TemplateTaskRules => Set<TemplateTaskRule>();
    public DbSet<InboundEvent> InboundEvents => Set<InboundEvent>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<Team> Teams => Set<Team>();
    public DbSet<TeamMember> TeamMembers => Set<TeamMember>();
    public DbSet<BenefitRule> BenefitRules => Set<BenefitRule>();
    public DbSet<FirstDayInfo> FirstDayInfos => Set<FirstDayInfo>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<Handover> Handovers => Set<Handover>();
    public DbSet<ProbationEvaluation> ProbationEvaluations => Set<ProbationEvaluation>();
    public DbSet<ProgressReview> ProgressReviews => Set<ProgressReview>();
    public DbSet<MagicLinkToken> MagicLinkTokens => Set<MagicLinkToken>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<FaqEntry> FaqEntries => Set<FaqEntry>();
    public DbSet<SupportRequest> SupportRequests => Set<SupportRequest>();
    public DbSet<PulseResponse> PulseResponses => Set<PulseResponse>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // ---- ตาราง / คีย์ / index ----
        b.Entity<NewHire>(e =>
        {
            e.ToTable("new_hires");
            e.HasIndex(x => x.ManpowerEmployeeId).IsUnique();
            e.HasIndex(x => x.CompanyEmail).IsUnique().HasFilter("company_email IS NOT NULL");
            e.HasIndex(x => x.AuthentikSub).IsUnique().HasFilter("authentik_sub IS NOT NULL");
        });

        b.Entity<OnboardingTemplate>(e =>
        {
            e.ToTable("onboarding_templates");
            e.HasIndex(x => new { x.EmploymentType, x.Version }).IsUnique();
            // ประเภทการจ้างละ 1 แม่แบบที่ active
            e.HasIndex(x => x.EmploymentType).IsUnique().HasFilter("is_active = true");
        });

        b.Entity<TemplateTask>(e =>
        {
            e.ToTable("template_tasks", t => t.HasCheckConstraint(
                "ck_template_tasks_assignee_team",
                "(assignee_type = 'team' AND assignee_team_id IS NOT NULL) OR (assignee_type <> 'team' AND assignee_team_id IS NULL)"));
            e.HasIndex(x => new { x.TemplateId, x.TaskCode }).IsUnique();
            e.HasOne(x => x.Template).WithMany(t => t.Tasks).HasForeignKey(x => x.TemplateId);
            e.HasOne(x => x.AssigneeTeam).WithMany().HasForeignKey(x => x.AssigneeTeamId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<TemplateTaskRule>(e =>
        {
            e.ToTable("template_task_rules");
            e.HasOne(x => x.TemplateTask).WithMany(t => t.Rules).HasForeignKey(x => x.TemplateTaskId);
        });

        b.Entity<OnboardingPlan>(e =>
        {
            e.ToTable("onboarding_plans");
            e.HasOne(x => x.NewHire).WithMany(n => n.Plans).HasForeignKey(x => x.NewHireId);
            e.HasOne(x => x.Template).WithMany().HasForeignKey(x => x.TemplateId).OnDelete(DeleteBehavior.Restrict);
            // 1 คนมี 1 แผนที่ยังไม่จบ
            e.HasIndex(x => x.NewHireId).IsUnique().HasFilter("status NOT IN ('completed','cancelled')");
        });

        b.Entity<PlanTask>(e =>
        {
            e.ToTable("plan_tasks", t => t.HasCheckConstraint(
                "ck_plan_tasks_assignee_team",
                "(assignee_type = 'team' AND assignee_team_id IS NOT NULL) OR (assignee_type <> 'team' AND assignee_team_id IS NULL)"));
            e.HasIndex(x => new { x.PlanId, x.TaskCode }).IsUnique();
            e.HasIndex(x => new { x.AssigneeType, x.AssigneeTeamId, x.Status });
            e.HasOne(x => x.Plan).WithMany(p => p.Tasks).HasForeignKey(x => x.PlanId);
            e.HasOne(x => x.SourceTemplateTask).WithMany().HasForeignKey(x => x.SourceTemplateTaskId)
                .OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.AssigneeTeam).WithMany().HasForeignKey(x => x.AssigneeTeamId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.BlockedWaitingTeam).WithMany().HasForeignKey(x => x.BlockedWaitingTeamId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Document>(e =>
        {
            e.ToTable("documents");
            e.HasIndex(x => x.StorageKey).IsUnique();
            e.HasOne(x => x.PlanTask).WithMany(t => t.Documents).HasForeignKey(x => x.PlanTaskId);
        });

        b.Entity<Handover>(e =>
        {
            e.ToTable("handovers");
            e.HasKey(x => x.PlanTaskId);
            e.HasOne(x => x.PlanTask).WithOne(t => t.Handover).HasForeignKey<Handover>(x => x.PlanTaskId);
        });

        b.Entity<ProbationEvaluation>(e =>
        {
            e.ToTable("probation_evaluations");
            e.HasIndex(x => new { x.PlanId, x.Round }).IsUnique();
            e.Property(x => x.Criteria).HasColumnType("jsonb");
            e.HasOne(x => x.Plan).WithMany(p => p.Evaluations).HasForeignKey(x => x.PlanId);
        });

        b.Entity<ProgressReview>(e =>
        {
            e.ToTable("progress_reviews");
            e.HasIndex(x => new { x.PlanId, x.Checkpoint, x.Reviewer }).IsUnique();
            e.Property(x => x.Criteria).HasColumnType("jsonb");
            e.Property(x => x.Focus).HasColumnType("jsonb");
            e.HasOne(x => x.Plan).WithMany(p => p.Reviews).HasForeignKey(x => x.PlanId);
        });

        b.Entity<InboundEvent>(e =>
        {
            e.ToTable("inbound_events");
            e.HasKey(x => x.EventId);
            e.HasOne(x => x.NewHire).WithMany().HasForeignKey(x => x.NewHireId);
        });

        b.Entity<UserRole>(e =>
        {
            e.ToTable("user_roles");
            e.HasIndex(x => new { x.EmployeeEmail, x.Role, x.ScopeId }).IsUnique();
        });

        b.Entity<Team>(e =>
        {
            e.ToTable("teams");
            e.HasIndex(x => x.Code).IsUnique();
        });

        b.Entity<TeamMember>(e =>
        {
            e.ToTable("team_members");
            e.HasKey(x => new { x.TeamId, x.EmployeeEmail });
            e.HasOne(x => x.Team).WithMany(t => t.Members).HasForeignKey(x => x.TeamId);
        });

        b.Entity<BenefitRule>().ToTable("benefit_rules");

        b.Entity<FirstDayInfo>(e =>
        {
            e.ToTable("first_day_info");
            e.HasOne(x => x.Template).WithMany().HasForeignKey(x => x.TemplateId);
        });

        b.Entity<MagicLinkToken>(e =>
        {
            e.ToTable("magic_link_tokens");
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne(x => x.NewHire).WithMany().HasForeignKey(x => x.NewHireId);
        });

        b.Entity<OutboxMessage>(e =>
        {
            e.ToTable("outbox_messages");
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.HasIndex(x => new { x.Status, x.NextRetryAt });
            e.HasIndex(x => x.DedupeKey).IsUnique().HasFilter("dedupe_key IS NOT NULL");
        });

        b.Entity<AuditLog>(e =>
        {
            e.ToTable("audit_logs");
            e.Property(x => x.Before).HasColumnType("jsonb");
            e.Property(x => x.After).HasColumnType("jsonb");
            e.HasIndex(x => new { x.Entity, x.EntityId });
            e.HasIndex(x => x.At);
        });

        b.Entity<FaqEntry>(e =>
        {
            e.ToTable("faq_entries");
            e.HasIndex(x => x.IsPublished);
            e.HasOne(x => x.Team).WithMany().HasForeignKey(x => x.TeamId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<SupportRequest>(e =>
        {
            e.ToTable("support_requests");
            e.HasIndex(x => new { x.TeamId, x.Status });
            e.HasIndex(x => new { x.NewHireId, x.CreatedAt });
            e.HasOne(x => x.NewHire).WithMany().HasForeignKey(x => x.NewHireId);
            e.HasOne(x => x.Plan).WithMany().HasForeignKey(x => x.PlanId);
            e.HasOne(x => x.Team).WithMany().HasForeignKey(x => x.TeamId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PulseResponse>(e =>
        {
            e.ToTable("pulse_responses");
            e.HasIndex(x => new { x.PlanId, x.Moment }).IsUnique();
            e.HasOne(x => x.Plan).WithMany().HasForeignKey(x => x.PlanId);
        });

        // ---- กติการ่วม: ชื่อคอลัมน์ snake_case + enum เป็นข้อความ snake_case ----
        foreach (var entity in b.Model.GetEntityTypes())
        {
            foreach (var p in entity.GetProperties())
            {
                p.SetColumnName(SnakeCase.From(p.Name));

                if (p.ClrType.IsEnum)
                {
                    var converter = (ValueConverter)Activator.CreateInstance(
                        typeof(SnakeCaseEnumConverter<>).MakeGenericType(p.ClrType))!;
                    p.SetValueConverter(converter);
                }
            }
        }
    }
}
