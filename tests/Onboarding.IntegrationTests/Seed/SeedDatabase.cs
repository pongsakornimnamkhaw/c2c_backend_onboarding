using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Onboarding.Application.Abstractions;
using Onboarding.Infrastructure;
using Onboarding.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

namespace Onboarding.IntegrationTests.Seed;

/// <summary>PostgreSQL จริงใน container (ต้องเปิด Docker) — แต่ละเทสต์ใช้ฐานข้อมูลใหม่ของตัวเอง</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16").Build();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    public string NewDatabaseConnectionString() => new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
    {
        Database = "db_" + Guid.NewGuid().ToString("N"),
    }.ConnectionString;

    /// <summary>ประกอบ service แบบเดียวกับแอปจริง (AddInfrastructure) ชี้ไปฐานข้อมูลใหม่</summary>
    public ServiceProvider CreateServices(string environment = "Development", params (string Key, string Value)[] settings)
    {
        var connection = NewDatabaseConnectionString();

        var host = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = environment,
        });
        var values = settings.ToDictionary(s => s.Key, s => (string?)s.Value);
        values["ConnectionStrings:Onboarding"] = connection;
        host.Configuration.AddInMemoryCollection(values);
        host.Services.AddSingleton<ICurrentUser, NoUser>();
        host.Services.AddInfrastructure(host.Configuration, host.Environment);
        return host.Services.BuildServiceProvider();
    }

    private sealed class NoUser : ICurrentUser
    {
        public string? Email => null;
    }
}

internal static class SeedDatabaseExtensions
{
    /// <summary>ผลเดียวกับ dotnet ef database update: migrate แล้ว seed</summary>
    public static async Task<OnboardingDbContext> MigrateAsync(this IServiceScope scope)
    {
        var db = scope.ServiceProvider.GetRequiredService<OnboardingDbContext>();
        await db.Database.MigrateAsync();
        db.ChangeTracker.Clear();
        return db;
    }
}
