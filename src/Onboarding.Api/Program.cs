using System.Text.Json;
using System.Text.Json.Serialization;
using Onboarding.Api.Endpoints;
using Onboarding.Api.Endpoints.Hr;
using Onboarding.Api.Endpoints.Integrations;
using Onboarding.Api.Middleware;
using Onboarding.Api.Security;
using Onboarding.Api.Workers;
using Onboarding.Application;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auth;
using Onboarding.Application.Common;
using Onboarding.Infrastructure;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((ctx, cfg) => cfg
    .ReadFrom.Configuration(ctx.Configuration)
    .WriteTo.Console());

builder.Services.AddOpenApi();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();   // ต้องมาก่อน AddInfrastructure (AuditLogInterceptor ใช้)
builder.Services.Configure<AppOptions>(builder.Configuration.GetSection("App"));
builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection("Auth"));
builder.Services.AddSessionCookie();
builder.Services.AddSsoLogin(builder.Configuration, builder.Environment);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [])
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));
// enum ใน JSON เป็นข้อความ snake_case ตามสัญญากับ frontend
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));
    // ทีมและแม่แบบส่ง entity ที่มีตัวชี้กลับ (member.team, task.template) — ไม่ตั้งค่านี้จะตอบ 500
    o.SerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
});
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);

if (builder.Configuration.GetValue("Workers:OutboxEnabled", true))
    builder.Services.AddHostedService<OutboxDispatcher>();
if (builder.Configuration.GetValue("Workers:DailySchedulerEnabled", true))
    builder.Services.AddHostedService<DailyScheduler>();

var app = builder.Build();

app.UseMiddleware<ErrorHandling>();
app.UseSerilogRequestLogging();
app.UseCors();
app.UseAuthentication();
app.UseDevAuthWhenEnabled();   // ล้มตอนสตาร์ตถ้าเปิดนอก Development
app.UseMiddleware<SessionGuard>();
app.UseMiddleware<ApiKeyAuth>();
app.UseMiddleware<AuditContext>();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// Map Endpoints เรียงตามตัวอักษร A–Z เพื่อลด Merge Conflict ระหว่าง Dev A / Dev B (ตาม AGENTS.md)
app.MapAssistantEndpoints();
app.MapAuditEndpoints();
app.MapAuthEndpoints();
app.MapDashboardEndpoints();
app.MapDocumentsEndpoints();
app.MapFaqEndpoints();
app.MapManpowerEventsEndpoints();
app.MapMeEndpoints();
app.MapOutboxEndpoints();
app.MapPlansEndpoints();
app.MapProbationEndpoints();
app.MapProgressEndpoints();
app.MapPulseEndpoints();
app.MapSupportRequestsEndpoints();
app.MapTasksEndpoints();
app.MapTeamsEndpoints();
app.MapTemplatesEndpoints();

app.Run();

public partial class Program;   // ให้ WebApplicationFactory<Program> ใช้ในเทสต์
