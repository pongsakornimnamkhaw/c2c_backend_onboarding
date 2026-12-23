using Onboarding.UnitTests.DevB;

namespace Onboarding.UnitTests.Auth;

public class SsoAccountLinkerTests
{
    [Fact]
    public async Task Resolve_returns_roles_of_staff_and_links_new_hire_subject()
    {
        using var w = new World();
        var hr = await w.Sso.ResolveAsync(World.Hr, "sub-hr");
        Assert.Equal(["HQ"], hr!.HrScopes);
        Assert.Equal(["HR"], hr.Teams);
        Assert.True((await w.Sso.ResolveAsync(World.Manager, null))!.IsManager);

        w.Hire.CompanyEmail = "palm@company.test";
        await w.Db.SaveChangesAsync();
        Assert.Equal(w.Hire.Id, (await w.Sso.ResolveAsync("palm@company.test", "sub-palm"))!.NewHireId);
        Assert.Equal("sub-palm", w.Hire.AuthentikSub);
    }

    [Fact]
    public async Task Resolve_returns_null_for_an_unknown_email()
    {
        using var w = new World();
        Assert.Null(await w.Sso.ResolveAsync("stranger@company.test", "sub-x"));
    }
}
