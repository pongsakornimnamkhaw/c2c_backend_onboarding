using Onboarding.Api.Middleware;
using Onboarding.Api.Security;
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

// Worker (OutboxDispatcher, DailyScheduler) ยังไม่ลงทะเบียน — ลงเมื่อ implement แล้ว
// ถ้ารันหลาย instance: dispatcher ต้อง claim ด้วย OutboxClaim.ClaimBatchAsync และ scheduler ต้องใส่ DedupeKey ทุกรายการ

var app = builder.Build();

app.UseSerilogRequestLogging();
app.UseDevAuthWhenEnabled();   // ล้มตอนสตาร์ตถ้าเปิดนอก Development

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// TODO: map endpoints — Auth, Me, Tasks, Plans, Documents, Probation, Hr/*, Integrations/Manpower

app.Run();

public partial class Program;   // ให้ WebApplicationFactory<Program> ใช้ในเทสต์
