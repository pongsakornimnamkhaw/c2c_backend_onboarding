using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Onboarding.Application.Abstractions;
using Onboarding.Infrastructure.Persistence;
using Onboarding.IntegrationTests.Seed;

namespace Onboarding.IntegrationTests.Api;

public sealed class CapturedEmail : IEmailSender
{
    public List<(string To, string Subject, string Body)> Sent { get; } = [];
    public Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default)
    {
        Sent.Add((to, subject, htmlBody));
        return Task.CompletedTask;
    }
}

public sealed class MemoryStorage : IDocumentStorage
{
    public Dictionary<string, byte[]> Files { get; } = [];
    public async Task SaveAsync(string storageKey, Stream content, string mime, CancellationToken ct = default)
    {
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, ct);
        Files[storageKey] = copy.ToArray();
    }
    public Task<Uri> CreateDownloadUrlAsync(string storageKey, TimeSpan lifetime, CancellationToken ct = default)
        => Task.FromResult(new Uri($"https://storage.test/{storageKey}"));
}

/// <summary>แอปจริงต่อ PostgreSQL จริง พร้อมข้อมูลเดโม่ · นาฬิกา อีเมล และที่เก็บไฟล์เป็นของปลอม</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string Hr = "hr.demo@example.com";
    public const string It = "it.demo@example.com";
    public const string Manager = "somchai@example.com";
    public const string NewHire = "palm.demo@example.com";
    public const string InboundKey = "test-inbound-key";

    private readonly string _connection;

    private ApiFactory(string connection) => _connection = connection;

    /// <summary>วันแรกของน้องใหม่เดโม่ 09:00 (Asia/Bangkok)</summary>
    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2027, 2, 1, 2, 0, 0, TimeSpan.Zero));
    public CapturedEmail Email { get; } = new();
    public MemoryStorage Storage { get; } = new();

    public static async Task<ApiFactory> CreateAsync(PostgresFixture postgres)
    {
        var factory = new ApiFactory(postgres.NewDatabaseConnectionString());
        using var scope = factory.Services.CreateScope();
        await scope.MigrateAsync();
        return factory;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Onboarding", _connection);
        builder.UseSetting("DevAuth:Enabled", "true");
        builder.UseSetting("Integrations:InboundApiKey", InboundKey);
        builder.UseSetting("Seed:DevData", "true");
        builder.UseSetting("Workers:OutboxEnabled", "false");
        builder.UseSetting("Workers:DailySchedulerEnabled", "false");
        builder.UseSetting("Security:NationalIdKey", Convert.ToBase64String(new byte[32]));
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(Time);
            services.AddSingleton<IEmailSender>(Email);
            services.AddSingleton<IDocumentStorage>(Storage);
        });
    }

    /// <summary>พนักงานภายใน (แทน SSO ด้วย DevAuth)</summary>
    public HttpClient As(string email)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-User", email);
        return client;
    }

    /// <summary>น้องใหม่เข้าผ่าน magic link จริง ได้ session cookie</summary>
    public async Task<HttpClient> SignInNewHireAsync(string email = NewHire)
    {
        var client = CreateClient();
        (await client.PostAsJsonAsync("/api/auth/magic-link/request", new { email })).EnsureSuccessStatusCode();
        var body = Email.Sent[^1].Body;
        var start = body.IndexOf("token=", StringComparison.Ordinal) + 6;
        var token = body[start..body.IndexOf('"', start)];
        (await client.PostAsJsonAsync("/api/auth/magic-link/verify", new { token })).EnsureSuccessStatusCode();
        return client;
    }

    public async Task<T> QueryAsync<T>(Func<OnboardingDbContext, Task<T>> query)
    {
        using var scope = Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<OnboardingDbContext>());
    }

    public Task<int> TaskIdAsync(string code, string manpowerId = "DEMO-0001") => QueryAsync(db => db.PlanTasks
        .Where(t => t.TaskCode == code && t.Plan.NewHire.ManpowerEmployeeId == manpowerId)
        .Select(t => t.Id).SingleAsync());

    public Task<int> PlanIdAsync(string manpowerId = "DEMO-0001") => QueryAsync(db => db.OnboardingPlans
        .Where(p => p.NewHire.ManpowerEmployeeId == manpowerId).Select(p => p.Id).SingleAsync());
}

internal static class JsonHttpExtensions
{
    public static async Task<JsonElement> ReadJsonAsync(this Task<HttpResponseMessage> call)
    {
        var response = await call;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public static async Task<int> StatusAsync(this Task<HttpResponseMessage> call) => (int)(await call).StatusCode;
}
