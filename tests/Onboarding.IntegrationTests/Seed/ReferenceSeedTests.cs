using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.IntegrationTests.Seed;

public class ReferenceSeedTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Database_update_creates_the_six_teams_once()
    {
        await using var services = postgres.CreateServices();
        using var scope = services.CreateScope();

        await scope.MigrateAsync();
        var db = await scope.MigrateAsync();   // รันซ้ำต้องไม่เพิ่มแถวซ้ำ

        var codes = await db.Teams.Select(t => t.Code).ToListAsync();
        Assert.Equal(["ADMIN", "HR", "IT", "PAYROLL", "SAFETY", "TRAINING"], codes.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Database_update_creates_the_permanent_template_from_the_spec()
    {
        await using var services = postgres.CreateServices();
        using var scope = services.CreateScope();
        var db = await scope.MigrateAsync();

        var template = await db.OnboardingTemplates
            .Include(t => t.Tasks).ThenInclude(t => t.AssigneeTeam)
            .Include(t => t.Tasks).ThenInclude(t => t.Rules)
            .SingleAsync();
        Assert.Equal((EmploymentType.Permanent, 1, true, true, 119),
            (template.EmploymentType, template.Version, template.IsActive, template.HasProbation, template.ProbationDays));

        // ตารางตัวอย่างในสเปก: (offset, ผู้รับผิดชอบ, จำนวนงาน) — เอกสารแยกเป็น 7 งาน อบรมแยกรายสัปดาห์
        var rows = template.Tasks
            .GroupBy(t => (t.OffsetDays, Who: t.AssigneeTeam?.Code ?? t.AssigneeType.ToString()))
            .Select(g => (g.Key.OffsetDays, g.Key.Who, g.Count()))
            .OrderBy(r => r.OffsetDays).ThenBy(r => r.Who, StringComparer.Ordinal);
        Assert.Equal(
        [
            (-14, "HR", 1), (-14, "NewHire", 8), (-10, "Manager", 1), (-5, "ADMIN", 1), (-5, "IT", 2), (-5, "Manager", 1),
            (-3, "ADMIN", 1), (-3, "Manager", 1), (-3, "PAYROLL", 1), (-1, "HR", 1),
            (0, "ADMIN", 2), (0, "Buddy", 1), (0, "NewHire", 1), (0, "SAFETY", 1), (0, "TRAINING", 1),
            (7, "NewHire", 1), (14, "NewHire", 1), (21, "NewHire", 1), (28, "NewHire", 1),
            (29, "Manager", 1), (111, "System", 1), (118, "HR", 1),
        ], rows);

        string[] Codes(Func<TemplateTask, bool> match)
            => [.. template.Tasks.Where(match).Select(t => t.TaskCode).Order(StringComparer.Ordinal)];

        Assert.Equal(["ACCOUNT_SSO", "EMPLOYEE_BADGE", "IT_NOTEBOOK", "PPE"], Codes(t => t.IsBlocking));
        Assert.Equal(["BUDDY_SELECT", "BUDDY_WELCOME", "DAY30_FOLLOW_UP", "PARKING"], Codes(t => !t.IsMandatory));
        Assert.Equal(["EMPLOYEE_BADGE", "IT_NOTEBOOK", "PPE"], Codes(t => t.RequiresHandover));
        Assert.Equal(["PPE", "SAFETY_TRAINING"], Codes(t => t.Rules.Any(r => r.WorkLocation == "site")));
        Assert.Equal(2, template.Tasks.Sum(t => t.Rules.Count));
        Assert.Equal(
            ["bank_book", "criminal_check_consent", "education_certificate", "house_registration", "id_card",
                "medical_certificate", "photo", "tax_deduction"],
            template.Tasks.Where(t => t.RequiresUpload).Select(t => t.DocumentType!).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(template.Tasks, t => t.AllowManagerEdit);
    }

    [Fact]
    public async Task Database_update_does_not_overwrite_a_template_edited_by_hr()
    {
        await using var services = postgres.CreateServices();
        using var scope = services.CreateScope();
        var db = await scope.MigrateAsync();

        var template = await db.OnboardingTemplates.SingleAsync();
        template.Name = "แม่แบบที่ HR แก้";
        await db.SaveChangesAsync();

        db = await scope.MigrateAsync();

        Assert.Equal("แม่แบบที่ HR แก้", (await db.OnboardingTemplates.SingleAsync()).Name);
    }
}
