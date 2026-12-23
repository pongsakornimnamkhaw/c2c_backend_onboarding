using Onboarding.Api.Endpoints;
using Onboarding.Api.Endpoints.Hr;
using Onboarding.Api.Endpoints.Integrations;
using Onboarding.Api.Middleware;
using Onboarding.Api.Security;
using Onboarding.Api.Workers;
using Onboarding.Application;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auth;
using Onboarding.Infrastructure;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((ctx, cfg) => cfg
    .ReadFrom.Configuration(ctx.Configuration)
    .WriteTo.Console());

builder.Services.AddOpenApi();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();   // ต้องมาก่อน AddInfrastructure (AuditLogInterceptor ใช้)
builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection("Auth"));
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);

if (builder.Configuration.GetValue("Workers:OutboxEnabled", true))
    builder.Services.AddHostedService<OutboxDispatcher>();
// DailyScheduler (Dev B) ลงทะเบียนเมื่อ implement แล้ว — ต้องใส่ DedupeKey ทุกรายการ

var app = builder.Build();

app.UseMiddleware<ErrorHandling>();
app.UseSerilogRequestLogging();
app.UseDevAuthWhenEnabled();   // ล้มตอนสตาร์ตถ้าเปิดนอก Development
app.UseMiddleware<ApiKeyAuth>();
app.UseMiddleware<AuditContext>();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// Map Endpoints เรียงตามตัวอักษร A–Z เพื่อลด Merge Conflict ระหว่าง Dev A / Dev B (ตาม AGENTS.md)
app.MapAuditEndpoints();
app.MapManpowerEventsEndpoints();
app.MapOutboxEndpoints();
app.MapPlansEndpoints();
app.MapTeamsEndpoints();
app.MapTemplatesEndpoints();

app.Run();

public partial class Program;   // ให้ WebApplicationFactory<Program> ใช้ในเทสต์
