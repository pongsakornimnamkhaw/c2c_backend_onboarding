using FluentValidation;
using Microsoft.Extensions.Time.Testing;
using Onboarding.Application.Assistant;
using Onboarding.Application.Security;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;

namespace Onboarding.UnitTests.Assistant;

public class FaqServiceTests
{
    private static readonly FakeTimeProvider Clock = new(new DateTimeOffset(2026, 12, 29, 9, 0, 0, TimeSpan.FromHours(7)));

    private static (TestDbScope Scope, FaqService Service, Team ItTeam) Setup(string actorEmail, bool isHr = true)
    {
        var scope = new TestDbScope();
        var itTeam = new Team { Code = "IT", Name = "ฝ่ายไอที" };
        scope.Db.Teams.Add(itTeam);
        if (isHr)
            scope.Db.UserRoles.Add(new UserRole { EmployeeEmail = actorEmail, Role = Roles.Hr, ScopeId = "*" });
        scope.Db.SaveChanges();

        var user = new FakeCurrentUser(actorEmail);
        var auth = new ScopeAuthorizer(scope.Db, user);
        return (scope, new FaqService(scope.Db, auth, user, Clock), itTeam);
    }

    [Fact]
    public async Task Hr_can_create_list_update_and_delete_faq()
    {
        var (scope, service, itTeam) = Setup("hr@supalai.com", isHr: true);
        using var _ = scope;

        var created = await service.CreateAsync(new FaqRequest(
            "ลืมรหัสผ่านอีเมลบริษัททำอย่างไร",
            "ติดต่อฝ่ายไอทีเบอร์ต่อ 1234",
            "อีเมล รหัสผ่าน login",
            itTeam.Id,
            IsPublished: true));

        Assert.Equal("IT", created.TeamCode);
        Assert.Equal("hr@supalai.com", created.UpdatedBy);

        var list = await service.ListAsync();
        Assert.Single(list);

        var updated = await service.UpdateAsync(created.Id, new FaqRequest(
            "เข้าอีเมลบริษัทไม่ได้",
            "ติดต่อฝ่ายไอทีเพื่อรีเซ็ตรหัสผ่าน",
            "อีเมล,email,รหัสผ่าน",
            itTeam.Id,
            IsPublished: false,
            IsSampleData: true));

        Assert.Equal("เข้าอีเมลบริษัทไม่ได้", updated.Question);
        Assert.False(updated.IsPublished);
        Assert.True(updated.IsSampleData);

        await service.DeleteAsync(created.Id);
        Assert.Empty(await service.ListAsync());
    }

    [Fact]
    public async Task Non_hr_gets_forbidden_on_all_faq_operations()
    {
        var (scope, service, _) = Setup("manager@supalai.com", isHr: false);
        using var _ = scope;

        await Assert.ThrowsAsync<ForbiddenException>(() => service.ListAsync());
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.CreateAsync(new FaqRequest("Q", "A", "k", null)));
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.UpdateAsync(1, new FaqRequest("Q", "A", "k", null)));
        await Assert.ThrowsAsync<ForbiddenException>(() => service.DeleteAsync(1));
    }

    [Fact]
    public async Task Create_with_blank_question_or_answer_throws_validation_exception()
    {
        var (scope, service, _) = Setup("hr@supalai.com", isHr: true);
        using var _ = scope;

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.CreateAsync(new FaqRequest("   ", "คำตอบ", "", null)));
        await Assert.ThrowsAsync<ValidationException>(() =>
            service.CreateAsync(new FaqRequest("คำถาม", "", "", null)));
    }

    [Fact]
    public async Task Create_with_unknown_team_or_update_missing_faq_throws_not_found()
    {
        var (scope, service, _) = Setup("hr@supalai.com", isHr: true);
        using var _ = scope;

        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.CreateAsync(new FaqRequest("Q", "A", "", TeamId: 999)));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.UpdateAsync(999, new FaqRequest("Q", "A", "", null)));
        await Assert.ThrowsAsync<NotFoundException>(() => service.DeleteAsync(999));
    }
}
