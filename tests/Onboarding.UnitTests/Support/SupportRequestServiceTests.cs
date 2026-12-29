using FluentValidation;
using Microsoft.Extensions.Time.Testing;
using Onboarding.Application.Auth;
using Onboarding.Application.Outbox;
using Onboarding.Application.Security;
using Onboarding.Application.Support;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.UnitTests.Support;

public class SupportRequestServiceTests
{
    private static readonly FakeTimeProvider Clock = new(new DateTimeOffset(2026, 12, 29, 10, 0, 0, TimeSpan.FromHours(7)));

    private static (TestDbScope Scope, NewHire Hire, Team ItTeam, Team AdminTeam) SeedWorld()
    {
        var scope = new TestDbScope();
        var itTeam = new Team { Code = "IT", Name = "ฝ่ายไอที" };
        var adminTeam = new Team { Code = "ADMIN", Name = "ฝ่ายธุรการ" };
        scope.Db.Teams.AddRange(itTeam, adminTeam);

        var template = new OnboardingTemplate { Name = "แม่แบบประจำ", EmploymentType = EmploymentType.Permanent, Version = 1, IsActive = true };
        scope.Db.OnboardingTemplates.Add(template);
        scope.Db.SaveChanges();

        scope.Db.TeamMembers.AddRange(
            new TeamMember { TeamId = itTeam.Id, EmployeeEmail = "it.staff@supalai.com" },
            new TeamMember { TeamId = adminTeam.Id, EmployeeEmail = "admin.staff@supalai.com" });

        var hire = new NewHire
        {
            ManpowerEmployeeId = "EMP-002",
            FirstNameTh = "สุดา",
            LastNameTh = "รักดี",
            PersonalEmail = "suda@personal.test",
            EmploymentType = EmploymentType.Permanent,
            StartDate = new DateOnly(2027, 1, 5),
        };
        scope.Db.NewHires.Add(hire);
        scope.Db.SaveChanges();

        scope.Db.OnboardingPlans.Add(new OnboardingPlan
        {
            NewHireId = hire.Id,
            TemplateId = template.Id,
            ScopeId = "HQ",
            Status = PlanStatus.Active,
        });
        scope.Db.SaveChanges();

        return (scope, hire, itTeam, adminTeam);
    }

    private static SupportRequestService CreateService(TestDbScope scope, string email, int? newHireSessionId = null)
    {
        var user = new FakeCurrentUser(email) { NewHireSessionId = newHireSessionId };
        return new SupportRequestService(
            scope.Db,
            new NewHireIdentity(scope.Db, user),
            new ScopeAuthorizer(scope.Db, user),
            new OutboxService(scope.Db, Clock),
            Clock);
    }

    [Fact]
    public async Task Employee_opens_request_and_assigned_team_starts_and_resolves_it()
    {
        var (scope, hire, itTeam, _) = SeedWorld();
        using var _ = scope;

        var empSvc = CreateService(scope, hire.PersonalEmail!, hire.Id);
        var created = await empSvc.CreateAsync(new CreateSupportRequest(itTeam.Id, "เข้าอีเมลไม่ได้", "ขึ้นรหัสผ่านไม่ถูกต้อง"));

        Assert.Equal(SupportRequestStatus.Open, created.Status);
        Assert.Equal("IT", created.TeamCode);
        Assert.Single(await empSvc.ListMineAsync());
        Assert.Single(scope.Db.OutboxMessages, m => m.Type == OutboxTypes.Email);

        var itSvc = CreateService(scope, "it.staff@supalai.com");
        var queue = await itSvc.ListForMyTeamsAsync();
        Assert.Single(queue);

        var started = await itSvc.StartAsync(created.Id);
        Assert.Equal(SupportRequestStatus.InProgress, started.Status);
        Assert.Equal("it.staff@supalai.com", started.HandledBy);

        var resolved = await itSvc.ResolveAsync(created.Id, new ResolveSupportRequest("รีเซ็ตรหัสผ่านและส่งลิงก์ใหม่แล้ว"));
        Assert.Equal(SupportRequestStatus.Resolved, resolved.Status);
        Assert.Equal("รีเซ็ตรหัสผ่านและส่งลิงก์ใหม่แล้ว", resolved.ResolutionNote);
        Assert.Single(scope.Db.OutboxMessages, m => m.DedupeKey == $"support-resolved:{created.Id}");
    }

    [Fact]
    public async Task Other_team_cannot_see_or_handle_requests_not_assigned_to_them()
    {
        var (scope, hire, itTeam, _) = SeedWorld();
        using var _ = scope;

        var empSvc = CreateService(scope, hire.PersonalEmail!, hire.Id);
        var created = await empSvc.CreateAsync(new CreateSupportRequest(itTeam.Id, "เข้า VPN ไม่ได้", "เชื่อมต่อไม่ติด"));

        var adminSvc = CreateService(scope, "admin.staff@supalai.com");
        Assert.Empty(await adminSvc.ListForMyTeamsAsync());
        await Assert.ThrowsAsync<ForbiddenException>(() => adminSvc.StartAsync(created.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => adminSvc.ResolveAsync(created.Id, new ResolveSupportRequest("ปิดแทน")));
    }

    [Fact]
    public async Task Resolve_without_note_throws_validation_exception()
    {
        var (scope, hire, itTeam, _) = SeedWorld();
        using var _ = scope;

        var empSvc = CreateService(scope, hire.PersonalEmail!, hire.Id);
        var created = await empSvc.CreateAsync(new CreateSupportRequest(itTeam.Id, "จอเสีย", "เปิดไม่ติด"));

        var itSvc = CreateService(scope, "it.staff@supalai.com");
        await Assert.ThrowsAsync<ValidationException>(() => itSvc.ResolveAsync(created.Id, new ResolveSupportRequest("   ")));
    }
}
