using Microsoft.EntityFrameworkCore;
using Onboarding.Infrastructure.Persistence;

namespace Onboarding.IntegrationTests;

/// <summary>ตรวจว่า mapping ของ EF Core ถูกต้องโดยไม่ต้องมีฐานข้อมูล (GenerateCreateScript ไม่เปิด connection)</summary>
public class ModelTests
{
    private static string CreateScript()
    {
        var options = new DbContextOptionsBuilder<OnboardingDbContext>()
            .UseNpgsql("Host=localhost;Database=model_check;Username=x;Password=x")
            .Options;
        using var db = new OnboardingDbContext(options);
        return db.Database.GenerateCreateScript();
    }

    [Theory]
    [InlineData("new_hires")] [InlineData("onboarding_plans")] [InlineData("plan_tasks")]
    [InlineData("onboarding_templates")] [InlineData("template_tasks")] [InlineData("template_task_rules")]
    [InlineData("inbound_events")] [InlineData("user_roles")] [InlineData("teams")]
    [InlineData("team_members")] [InlineData("benefit_rules")] [InlineData("first_day_info")]
    [InlineData("documents")] [InlineData("handovers")] [InlineData("probation_evaluations")]
    [InlineData("magic_link_tokens")] [InlineData("outbox_messages")] [InlineData("audit_logs")]
    [InlineData("progress_reviews")]
    [InlineData("faq_entries")] [InlineData("support_requests")] [InlineData("pulse_responses")]
    public void Creates_table_from_the_database_document(string table)
        => Assert.Contains($"CREATE TABLE {table} ", CreateScript());

    [Fact]
    public void Uses_snake_case_columns_and_stores_enums_as_text()
    {
        var sql = CreateScript();
        Assert.Contains("due_date_overridden boolean NOT NULL", sql);
        Assert.Contains("status text NOT NULL", sql);   // plan_tasks.status เป็น text ไม่ใช่ integer
        Assert.DoesNotContain("\"DueDate", sql);
    }

    [Fact]
    public void Enforces_3nf_foreign_keys_constraints_and_unique_indexes()
    {
        var sql = CreateScript();
        Assert.Contains("ck_template_tasks_assignee_team", sql);
        Assert.Contains("ck_plan_tasks_assignee_team", sql);
        Assert.Contains("assignee_team_id integer", sql);
        Assert.Contains("REFERENCES teams (id) ON DELETE RESTRICT", sql);
        Assert.DoesNotContain("template_version", sql);
        Assert.Contains("authentik_sub text", sql);
        Assert.Contains("WHERE company_email IS NOT NULL", sql);
        Assert.Contains("WHERE authentik_sub IS NOT NULL", sql);
        Assert.Contains("stage text NOT NULL", sql);
        Assert.Contains("manager_name text", sql);
        Assert.Contains("buddy_name text", sql);
        Assert.Contains("buddy_position text", sql);
    }

    [Fact]
    public void Stores_the_pdpa_consent_time_on_new_hires()
        => Assert.Contains("pdpa_accepted_at timestamp with time zone,", CreateScript());

    [Fact]
    public void Enforces_unique_pulse_per_plan_and_moment_and_excludes_sensitive_tables_from_audit()
    {
        var sql = CreateScript();
        Assert.Contains("CREATE UNIQUE INDEX \"IX_pulse_responses_plan_id_moment\"", sql);
        Assert.True(Onboarding.Infrastructure.Persistence.Interceptors.AuditLogInterceptor.IsAudited(typeof(Onboarding.Domain.Entities.FaqEntry)));
        Assert.False(Onboarding.Infrastructure.Persistence.Interceptors.AuditLogInterceptor.IsAudited(typeof(Onboarding.Domain.Entities.SupportRequest)));
        Assert.False(Onboarding.Infrastructure.Persistence.Interceptors.AuditLogInterceptor.IsAudited(typeof(Onboarding.Domain.Entities.PulseResponse)));
    }
}
