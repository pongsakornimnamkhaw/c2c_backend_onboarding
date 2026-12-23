using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Onboarding.IntegrationTests;

public class ApiKeyAuthTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Integration_endpoint_rejects_missing_or_invalid_api_key_with_401()
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/integrations/manpower/events", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
