using Onboarding.Application.Security;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.UnitTests.Security;

/// <summary>กรณีทดสอบสิทธิ์และ T09 ตามสเปกข้อ 12 และ 16.1</summary>
public class ScopeAuthorizerTests
{
    [Fact]
    public async Task T09_employee_cannot_view_another_plan_and_hr_cannot_access_out_of_scope_document()
    {
        using var scope = new TestDbScope();
        var db = scope.Db;

        var team = new Team { Code = "HR", Name = "ฝ่ายบุคคล" };
        db.Teams.Add(team);
        var hire = new NewHire
        {
            ManpowerEmployeeId = "EMP-T09",
            FirstNameTh = "ปาล์ม",
            LastNameTh = "ใจดี",
            PersonalEmail = "palm@example.com",
            EmploymentType = EmploymentType.Permanent,
            StartDate = new DateOnly(2027, 2, 1),
        };
        db.NewHires.Add(hire);
        db.UserRoles.Add(new UserRole { EmployeeEmail = "hr-site-a@company.com", Role = Roles.Hr, ScopeId = "SITE-A" });
        await db.SaveChangesAsync();

        var plan = new OnboardingPlan
        {
            NewHireId = hire.Id,
            Status = PlanStatus.Active,
            ScopeId = "HQ",
            Tasks =
            [
                new()
                {
                    TaskCode = "ID_CARD",
                    Title = "บัตรประชาชน",
                    AssigneeType = AssigneeType.NewHire,
                    DueDate = new DateOnly(2027, 1, 20),
                    Documents = [new() { DocType = "id_card", StorageKey = "k1", FileName = "id.pdf", Mime = "application/pdf", SizeBytes = 100 }],
                },
            ],
        };
        db.OnboardingPlans.Add(plan);
        await db.SaveChangesAsync();
        var docId = plan.Tasks[0].Documents[0].Id;

        var otherEmployeeAuth = new ScopeAuthorizer(db, new FakeCurrentUser("stranger@example.com"));
        await Assert.ThrowsAsync<ForbiddenException>(() => otherEmployeeAuth.RequireCanViewPlanAsync(plan.Id));

        var outOfScopeHrAuth = new ScopeAuthorizer(db, new FakeCurrentUser("hr-site-a@company.com"));
        await Assert.ThrowsAsync<ForbiddenException>(() => outOfScopeHrAuth.RequireCanDownloadDocumentAsync(docId));

        var ownerAuth = new ScopeAuthorizer(db, new FakeCurrentUser("palm@example.com"));
        await ownerAuth.RequireCanViewPlanAsync(plan.Id);
        await ownerAuth.RequireCanDownloadDocumentAsync(docId);
    }
}
