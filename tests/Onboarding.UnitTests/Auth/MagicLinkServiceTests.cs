using Microsoft.EntityFrameworkCore;
using Onboarding.Domain.Enums;
using Onboarding.UnitTests.DevB;

namespace Onboarding.UnitTests.Auth;

public class MagicLinkServiceTests
{
    private static string TokenFrom(World w)
    {
        var body = w.Email.Sent[^1].Body;
        var start = body.IndexOf("token=", StringComparison.Ordinal) + 6;
        return body[start..body.IndexOf('"', start)];
    }

    [Fact]
    public async Task Request_emails_a_link_and_stores_only_the_hash()
    {
        using var w = new World();
        await w.MagicLinks.RequestAsync(World.HireEmail.ToUpperInvariant());

        Assert.Equal(World.HireEmail, w.Email.Sent.Single().To);
        var stored = await w.Db.MagicLinkTokens.SingleAsync();
        Assert.NotEqual(TokenFrom(w), stored.TokenHash);
        Assert.False(await w.Db.OutboxMessages.AnyAsync());   // ลิงก์เต็มต้องไม่ถูกเก็บลงฐานข้อมูล
    }

    [Fact]
    public async Task Request_is_limited_to_three_per_hour()
    {
        using var w = new World();
        for (var i = 0; i < 5; i++) await w.MagicLinks.RequestAsync(World.HireEmail);
        Assert.Equal(3, w.Email.Sent.Count);

        w.Time.Advance(TimeSpan.FromMinutes(61));
        await w.MagicLinks.RequestAsync(World.HireEmail);
        Assert.Equal(4, w.Email.Sent.Count);
    }

    [Fact]
    public async Task Request_sends_nothing_for_unknown_email_or_eight_days_after_start()
    {
        using var w = new World();
        await w.MagicLinks.RequestAsync("nobody@personal.test");
        w.Time.SetUtcNow(World.At(2027, 2, 9));
        await w.MagicLinks.RequestAsync(World.HireEmail);
        Assert.Empty(w.Email.Sent);
    }

    [Fact]
    public async Task Verify_works_once_and_not_after_fifteen_minutes()
    {
        using var w = new World();
        await w.MagicLinks.RequestAsync(World.HireEmail);
        var token = TokenFrom(w);

        var session = await w.MagicLinks.VerifyAsync(token);
        Assert.Equal(w.Hire.Id, session!.NewHireId);
        Assert.Equal(w.Time.GetUtcNow().AddDays(7), session.ExpiresAt);
        Assert.Null(await w.MagicLinks.VerifyAsync(token));

        await w.MagicLinks.RequestAsync(World.HireEmail);
        var second = TokenFrom(w);
        w.Time.Advance(TimeSpan.FromMinutes(16));
        Assert.Null(await w.MagicLinks.VerifyAsync(second));
    }

    [Fact]
    public async Task Cancelled_plan_blocks_the_link_and_the_session()
    {
        using var w = new World();
        await w.MagicLinks.RequestAsync(World.HireEmail);
        var token = TokenFrom(w);
        w.Plan.Status = PlanStatus.Cancelled;
        await w.Db.SaveChangesAsync();

        Assert.Null(await w.MagicLinks.VerifyAsync(token));
        Assert.False(await w.MagicLinks.IsSessionActiveAsync(w.Hire.Id));
    }

    [Fact]
    public async Task Pdpa_acceptance_keeps_the_first_time()
    {
        using var w = new World().AsNewHire();
        var first = await w.MagicLinks.AcceptPdpaAsync();
        w.Time.Advance(TimeSpan.FromDays(1));
        Assert.Equal(first, await w.MagicLinks.AcceptPdpaAsync());
    }
}
