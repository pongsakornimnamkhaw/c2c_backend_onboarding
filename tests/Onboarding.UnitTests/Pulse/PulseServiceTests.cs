using FluentValidation;
using Microsoft.Extensions.Time.Testing;
using Onboarding.Application.Auth;
using Onboarding.Application.Pulse;
using Onboarding.Application.Security;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.UnitTests.Pulse;

public class PulseServiceTests
{
    private static readonly FakeTimeProvider Clock = new(new DateTimeOffset(2026, 12, 29, 11, 0, 0, TimeSpan.FromHours(7)));

    private static (TestDbScope Scope, NewHire HireHq, NewHire HireSite) SeedWorld()
    {
        var scope = new TestDbScope();
        var template = new OnboardingTemplate { Name = "แม่แบบประจำ", EmploymentType = EmploymentType.Permanent, Version = 1, IsActive = true };
        scope.Db.OnboardingTemplates.Add(template);
        scope.Db.SaveChanges();

        var hireHq = new NewHire
        {
            ManpowerEmployeeId = "EMP-HQ",
            FirstNameTh = "วิชัย",
            LastNameTh = "ดีมาก",
            PersonalEmail = "wichai@personal.test",
            EmploymentType = EmploymentType.Permanent,
            StartDate = new DateOnly(2027, 1, 5),
            Department = "IT",
        };
        var hireSite = new NewHire
        {
            ManpowerEmployeeId = "EMP-SITE",
            FirstNameTh = "มานี",
            LastNameTh = "มีใจ",
            PersonalEmail = "manee@personal.test",
            EmploymentType = EmploymentType.Permanent,
            StartDate = new DateOnly(2027, 1, 5),
            Department = "Site",
        };
        scope.Db.NewHires.AddRange(hireHq, hireSite);
        scope.Db.SaveChanges();

        scope.Db.OnboardingPlans.AddRange(
            new OnboardingPlan { NewHireId = hireHq.Id, TemplateId = template.Id, ScopeId = "HQ", ManagerEmail = "boss@supalai.com", Status = PlanStatus.Active },
            new OnboardingPlan { NewHireId = hireSite.Id, TemplateId = template.Id, ScopeId = "SITE-A", ManagerEmail = "boss@supalai.com", Status = PlanStatus.Active });

        scope.Db.UserRoles.Add(new UserRole { EmployeeEmail = "hr.hq@supalai.com", Role = Roles.Hr, ScopeId = "HQ" });
        scope.Db.SaveChanges();

        return (scope, hireHq, hireSite);
    }

    private static PulseService CreateService(TestDbScope scope, string email, int? newHireSessionId = null)
    {
        var user = new FakeCurrentUser(email) { NewHireSessionId = newHireSessionId };
        return new PulseService(
            scope.Db,
            new NewHireIdentity(scope.Db, user),
            new ScopeAuthorizer(scope.Db, user),
            Clock);
    }

    [Fact]
    public async Task Employee_submits_pulse_once_per_moment_and_duplicate_throws_domain_exception()
    {
        var (scope, hireHq, _) = SeedWorld();
        using var _ = scope;

        var empSvc = CreateService(scope, hireHq.PersonalEmail!, hireHq.Id);
        var saved = await empSvc.SubmitAsync(new SubmitPulseRequest(PulseMoment.Day7, 4, "ทีมดูแลดีมาก", WantsContact: false));

        Assert.Equal(PulseMoment.Day7, saved.Moment);
        Assert.Equal(4, saved.Mood);
        Assert.Single(await empSvc.ListMineAsync());

        await Assert.ThrowsAsync<ConflictException>(() =>
            empSvc.SubmitAsync(new SubmitPulseRequest(PulseMoment.Day7, 5, "ส่งซ้ำ", WantsContact: false)));
    }

    [Fact]
    public async Task Invalid_mood_or_missing_moment_throws_validation_exception()
    {
        var (scope, hireHq, _) = SeedWorld();
        using var _ = scope;

        var empSvc = CreateService(scope, hireHq.PersonalEmail!, hireHq.Id);
        await Assert.ThrowsAsync<ValidationException>(() =>
            empSvc.SubmitAsync(new SubmitPulseRequest(PulseMoment.Day1, 0, null, false)));
        await Assert.ThrowsAsync<ValidationException>(() =>
            empSvc.SubmitAsync(new SubmitPulseRequest(PulseMoment.Day1, 6, null, false)));
        await Assert.ThrowsAsync<ValidationException>(() =>
            empSvc.SubmitAsync(new SubmitPulseRequest(null, 3, null, false)));
    }

    [Fact]
    public async Task Hr_sees_only_in_scope_pulses_and_manager_gets_forbidden()
    {
        var (scope, hireHq, hireSite) = SeedWorld();
        using var _ = scope;

        await CreateService(scope, hireHq.PersonalEmail!, hireHq.Id)
            .SubmitAsync(new SubmitPulseRequest(PulseMoment.Day7, 2, "อยากคุยเพิ่มเติม", WantsContact: true));
        await CreateService(scope, hireSite.PersonalEmail!, hireSite.Id)
            .SubmitAsync(new SubmitPulseRequest(PulseMoment.Day7, 5, "ดีมาก", WantsContact: false));

        var hrHqSvc = CreateService(scope, "hr.hq@supalai.com");
        var list = await hrHqSvc.ListForHrAsync();
        Assert.Single(list);
        Assert.Equal("HQ", list[0].ScopeId);
        Assert.True(list[0].WantsContact);

        var managerSvc = CreateService(scope, "boss@supalai.com");
        await Assert.ThrowsAsync<ForbiddenException>(() => managerSvc.ListForHrAsync());
    }
}
