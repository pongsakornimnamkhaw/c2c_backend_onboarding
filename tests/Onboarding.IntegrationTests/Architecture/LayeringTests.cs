using System.Reflection;
using Onboarding.Application.Abstractions;
using Onboarding.Domain.Entities;
using Onboarding.Infrastructure.Persistence;

namespace Onboarding.IntegrationTests.Architecture;

/// <summary>กันโค้ดผิดชั้น: ชั้นในห้ามรู้จักชั้นนอก (Domain ← Application ← Infrastructure/Api)</summary>
public class LayeringTests
{
    private static readonly Assembly Domain = typeof(PlanTask).Assembly;
    private static readonly Assembly Application = typeof(IEmailSender).Assembly;
    private static readonly Assembly Infrastructure = typeof(OnboardingDbContext).Assembly;

    private static IEnumerable<string> References(Assembly a) => a.GetReferencedAssemblies().Select(r => r.Name!);

    [Fact]
    public void Domain_references_no_project_and_no_package()
    {
        var refs = References(Domain).Where(n => !n.StartsWith("System", StringComparison.Ordinal) && n != "netstandard");
        Assert.Empty(refs);
    }

    [Fact]
    public void Application_does_not_reference_Infrastructure_Api_or_the_Npgsql_provider()
    {
        var refs = References(Application).ToList();
        Assert.DoesNotContain("Onboarding.Infrastructure", refs);
        Assert.DoesNotContain("Onboarding.Api", refs);
        Assert.DoesNotContain(refs, n => n.StartsWith("Npgsql", StringComparison.Ordinal));
    }

    [Fact]
    public void Infrastructure_does_not_reference_Api()
        => Assert.DoesNotContain("Onboarding.Api", References(Infrastructure));

    // ทุก interface ที่ Infrastructure implement ต้องประกาศไว้ที่ Application (กันกลับไปวาง interface ผิดชั้นอีก)
    [Fact]
    public void Interfaces_implemented_by_Infrastructure_are_declared_in_Application()
    {
        var wrong = Infrastructure.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false })
            .SelectMany(t => t.GetInterfaces())
            .Where(i => i.Namespace?.StartsWith("Onboarding", StringComparison.Ordinal) == true)
            .Where(i => i.Assembly != Application && i.Assembly != Infrastructure)
            .Distinct();
        Assert.Empty(wrong);

        var declaredInInfra = Infrastructure.GetTypes().Where(t => t.IsInterface && t.Name.StartsWith('I'));
        Assert.Empty(declaredInInfra);
    }
}
