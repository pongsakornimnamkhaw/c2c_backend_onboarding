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
}