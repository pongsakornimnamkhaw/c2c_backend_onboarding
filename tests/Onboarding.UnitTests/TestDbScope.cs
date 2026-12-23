using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Infrastructure.Persistence;

namespace Onboarding.UnitTests;

internal sealed class FakeCurrentUser(string? email) : ICurrentUser
{
    public string? Email { get; set; } = email;
    public int? NewHireSessionId { get; set; }
}

internal sealed class FakeNationalIdEncryptor : INationalIdEncryptor
{
    public string Encrypt(string plainText) => $"enc:{plainText}";
    public string Decrypt(string cipherText) => cipherText.StartsWith("enc:", StringComparison.Ordinal) ? cipherText[4..] : cipherText;
}

internal sealed class TestDbScope : IDisposable
{
    private readonly SqliteConnection _connection;
    public OnboardingDbContext Db { get; }

    public TestDbScope()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        var options = new DbContextOptionsBuilder<OnboardingDbContext>()
            .UseSqlite(_connection)
            .Options;
        Db = new OnboardingDbContext(options);
        Db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        Db.Dispose();
        _connection.Dispose();
    }
}
