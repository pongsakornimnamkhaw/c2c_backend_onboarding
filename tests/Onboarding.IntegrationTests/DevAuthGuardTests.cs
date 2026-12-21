using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Onboarding.IntegrationTests;

/// <summary>DevAuth ข้ามการล็อกอิน จึงต้องสตาร์ตไม่ขึ้นถ้าเปิดไว้นอก Development</summary>
public class DevAuthGuardTests
{
    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void App_refuses_to_start_when_DevAuth_is_enabled_outside_Development(string environment)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment(environment);
            b.UseSetting("DevAuth:Enabled", "true");
        });

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("DevAuth", ex.ToString());
    }

    [Fact]
    public void Mock_manpower_mode_is_refused_outside_Development()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("Manpower:Mode", "Mock");
        });

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("Mock", ex.ToString());
    }

    [Fact]
    public void DevAuth_can_be_enabled_in_Development()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("DevAuth:Enabled", "true");
        });

        using var client = factory.CreateClient();   // ไม่ throw
    }
}
