using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Onboarding.Application.Abstractions;
using Onboarding.Infrastructure.Assistant;
using Onboarding.Infrastructure.Email;
using Onboarding.Infrastructure.Manpower;
using Onboarding.Infrastructure.Persistence;
using Onboarding.Infrastructure.Persistence.Interceptors;
using Onboarding.Infrastructure.Persistence.Seed.Dev;
using Onboarding.Infrastructure.Persistence.Seed.Reference;
using Onboarding.Infrastructure.Security;
using Onboarding.Infrastructure.Storage;

namespace Onboarding.Infrastructure;

public static class DependencyInjection
{
    /// <remarks>ต้องมี ICurrentUser ลงทะเบียนไว้ก่อน (Api เป็นผู้ implement) เพราะ AuditLogInterceptor ใช้</remarks>
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services, IConfiguration config, IHostEnvironment env)
    {
        var connectionString = config.GetConnectionString("Onboarding")
            ?? throw new InvalidOperationException("Missing connection string 'Onboarding'.");

        services.TryAddSingleton(TimeProvider.System);

        // ---- ข้อมูลเดโม่: ต้องเปิดเอง และเปิดได้เฉพาะ Development ----
        var seedDevData = config.GetValue<bool>("Seed:DevData");
        if (seedDevData && !env.IsDevelopment())
            throw new InvalidOperationException("Seed:DevData ใช้ได้เฉพาะ Development");

        // ---- ฐานข้อมูล + audit ----
        services.AddScoped<AuditLogInterceptor>();
        services.AddDbContext<OnboardingDbContext>((sp, o) => o
            .UseNpgsql(connectionString)
            .AddInterceptors(sp.GetRequiredService<AuditLogInterceptor>())
            // seed ทำงานตอน migrate (รวม dotnet ef database update)
            .UseSeeding((db, _) => Seed(db, seedDevData))
            .UseAsyncSeeding((db, _, _) =>
            {
                Seed(db, seedDevData);
                return Task.CompletedTask;
            }));
        services.AddScoped<IOnboardingDbContext>(sp => sp.GetRequiredService<OnboardingDbContext>());

        // ---- ความปลอดภัย / ไฟล์ / อีเมล / แชตบอต AI ----
        services.Configure<AssistantAiOptions>(config.GetSection("Assistant:Ai"));
        services.AddHttpClient<IAssistantAiMatcher, OpenAiCompatibleFaqMatcher>();
        services.Configure<SecurityOptions>(config.GetSection("Security"));
        services.Configure<StorageOptions>(config.GetSection("Storage"));
        services.Configure<EmailOptions>(config.GetSection("Email"));
        services.AddSingleton<ITokenHasher, TokenHasher>();
        services.AddSingleton<INationalIdEncryptor, NationalIdEncryptor>();
        services.AddSingleton<IDocumentStorage, AzureBlobDocumentStorage>();
        services.AddSingleton<IEmailSender, SmtpEmailSender>();

        // ---- Manpower ขาออก: Disabled (ค่าเริ่มต้น) | Mock (เฉพาะ Development) | Live ----
        services.Configure<ManpowerOptions>(config.GetSection("Manpower"));
        var mode = config.GetSection("Manpower").Get<ManpowerOptions>()?.Mode ?? ManpowerMode.Disabled;
        switch (mode)
        {
            case ManpowerMode.Disabled:
                services.AddSingleton<IManpowerClient, NullManpowerClient>();
                break;
            case ManpowerMode.Mock when env.IsDevelopment():
                services.AddSingleton<IManpowerClient, MockManpowerClient>();
                break;
            case ManpowerMode.Mock:
                throw new InvalidOperationException("Manpower:Mode = Mock ใช้ได้เฉพาะ Development");
            case ManpowerMode.Live:
                services.AddHttpClient<IManpowerClient, ManpowerClient>();
                break;
        }

        return services;
    }

    private static void Seed(DbContext db, bool includeDevData)
    {
        ReferenceSeeder.Seed(db);
        if (includeDevData) DevDataSeeder.Seed(db);
    }
}
