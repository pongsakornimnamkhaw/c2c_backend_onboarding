using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Onboarding.Application.Auditing;
using Onboarding.Application.Integrations;
using Onboarding.Application.Plans;
using Onboarding.Application.Security;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.UnitTests.Integrations;

public class ManpowerEventHandlerTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 15, 10, 0, 0, TimeSpan.FromHours(7));

    private static ManpowerEventHandler CreateHandler(TestDbScope scope, FakeTimeProvider time)
    {
        var user = new FakeCurrentUser("integration:manpower");
        var auth = new ScopeAuthorizer(scope.Db, user);
        var audit = new AuditTrail(scope.Db, user, time);
        return new ManpowerEventHandler(
            scope.Db,
            new FakeNationalIdEncryptor(),
            new PlanGenerator(scope.Db, auth, audit),
            new PlanRescheduler(scope.Db, audit),
            new PlanCancellation(scope.Db, time, audit),
            time);
    }

    [Fact]
    public async Task Accepted_event_creates_needs_template_plan_and_is_idempotent()
    {
        using var scope = new TestDbScope();
        var handler = CreateHandler(scope, new FakeTimeProvider(Now));

        var evt = new ManpowerInboundEvent(
            EventId: "evt-001",
            EventType: InboundEventTypes.Accepted,
            OccurredAt: Now,
            Employee: new ManpowerEmployeePayload(
                "EMP-100", "MPR-1", "ปาล์ม", "ใจดี", null, null, "1100100100101", "0812345678",
                "palm@example.com", EmploymentType.Permanent, new DateOnly(2027, 2, 1), new DateOnly(2027, 1, 15),
                "IT", "Developer", "office", "mgr@company.com", "หัวหน้า", "HQ"));

        var first = await handler.HandleAsync(evt);
        var second = await handler.HandleAsync(evt);

        Assert.False(first.Duplicate);
        Assert.Equal(PlanStatus.NeedsTemplate, first.PlanStatus);
        Assert.True(second.Duplicate);

        var hire = await scope.Db.NewHires.SingleAsync();
        Assert.Equal("enc:1100100100101", hire.NationalIdEncrypted);
        Assert.Equal(1, await scope.Db.OnboardingPlans.CountAsync());
    }

    [Fact]
    public async Task StartDateChanged_before_accepted_throws_conflict_409()
    {
        using var scope = new TestDbScope();
        var handler = CreateHandler(scope, new FakeTimeProvider(Now));

        var evt = new ManpowerInboundEvent(
            EventId: "evt-002",
            EventType: InboundEventTypes.StartDateChanged,
            OccurredAt: Now,
            Employee: new ManpowerEmployeePayload(
                "EMP-MISSING", null, "ปาล์ม", "ใจดี", null, null, null, null, null,
                EmploymentType.Permanent, new DateOnly(2027, 2, 5), null, null, null, null, null, null, null));

        await Assert.ThrowsAsync<ConflictException>(() => handler.HandleAsync(evt));
    }
}
