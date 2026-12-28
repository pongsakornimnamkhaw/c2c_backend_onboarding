using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Onboarding.Api.Workers;
using Onboarding.Domain.Enums;
using Onboarding.IntegrationTests.Seed;

namespace Onboarding.IntegrationTests.Api;

/// <summary>ครบ 5 ช่วง D-14 → วันที่ 119: เริ่มจาก event ของ Manpower (Dev A) จนปิดแผนด้วยผลทดลองงาน (Dev B)</summary>
public class EndToEndTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Id = "EMP-E2E";
    private const string PersonalEmail = "nida.e2e@personal.test";
    private const string CompanyEmail = "nida@company.test";
    private const string NationalId = "1103700000001";
    private const string Phone = "0810000001";
    private const string Manager = "lead.e2e@company.test";

    private static void At(ApiFactory app, int month, int day)
        => app.Time.AdjustTime(new DateTimeOffset(2027, month, day, 2, 0, 0, TimeSpan.Zero));   // 09:00 Bangkok

    private static Task RunSchedulerAsync(ApiFactory app)
        => new DailyScheduler(app.Services.GetRequiredService<IServiceScopeFactory>(), app.Time, NullLogger<DailyScheduler>.Instance).RunOnceAsync();

    private static async Task OkAsync(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.IsSuccessStatusCode, $"{response.RequestMessage!.RequestUri}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private static Task<int> TaskAsync(ApiFactory app, string code) => app.TaskIdAsync(code, Id);

    private static async Task DoAsync(ApiFactory app, HttpClient who, string code, object? body = null)
    {
        var id = await TaskAsync(app, code);
        await OkAsync(who.PostAsync($"/api/tasks/{id}/start", null));
        await OkAsync(body is null ? who.PostAsync($"/api/tasks/{id}/complete", null) : who.PostAsJsonAsync($"/api/tasks/{id}/complete", body));
    }

    [Fact]
    public async Task Full_journey_from_manpower_event_to_probation_pass()
    {
        await using var app = await ApiFactory.CreateAsync(postgres);
        At(app, 1, 18);   // D-14

        // ---- Manpower ส่งพนักงานใหม่ (endpoint ของ Dev A) ----
        var manpower = app.CreateClient();
        manpower.DefaultRequestHeaders.Add("X-Api-Key", ApiFactory.InboundKey);
        var evt = new
        {
            eventId = "e2e-1",
            eventType = "new_hire.accepted",
            occurredAt = "2027-01-18T09:00:00+07:00",
            employee = new
            {
                manpowerEmployeeId = Id, firstNameTh = "นิดา", lastNameTh = "ทดสอบ", nationalId = NationalId, phone = Phone,
                personalEmail = PersonalEmail, employmentType = "permanent", startDate = "2027-02-01",
                department = "ฝ่ายบัญชี", position = "Accountant", workLocation = "office", managerEmail = Manager, scopeId = "HQ",
            },
        };
        Assert.Equal(202, await manpower.PostAsJsonAsync("/api/integrations/manpower/events", evt).StatusAsync());
        Assert.Equal(200, await manpower.PostAsJsonAsync("/api/integrations/manpower/events", evt).StatusAsync());

        await RunSchedulerAsync(app);
        Assert.Contains(await app.QueryAsync(db => db.OutboxMessages.Select(m => m.Payload).ToListAsync()), p => p.Contains(PersonalEmail));

        // ---- ช่วง 1: เอกสาร ----
        var me = await app.SignInNewHireAsync(PersonalEmail);
        await OkAsync(me.PostAsync("/api/me/pdpa-accept", null));
        var hr = app.As(ApiFactory.Hr);
        var uploadTasks = await app.QueryAsync(db => db.PlanTasks
            .Where(t => t.Plan.NewHire.ManpowerEmployeeId == Id && t.RequiresUpload).Select(t => t.Id).ToListAsync());
        Assert.Equal(8, uploadTasks.Count);
        foreach (var taskId in uploadTasks)
        {
            var file = new ByteArrayContent("%PDF-1.7 e2e"u8.ToArray());
            file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            using var form = new MultipartFormDataContent { { JsonContent.Create(taskId), "taskId" }, { file, "file", "doc.pdf" } };
            var doc = (await me.PostAsync("/api/me/documents", form).ReadJsonAsync()).GetProperty("id").GetInt32();
            await OkAsync(hr.PostAsJsonAsync($"/api/documents/{doc}/review", new { decision = "approved" }));
        }

        // ---- ช่วง 2: เตรียมความพร้อม ----
        At(app, 1, 25);
        var it = app.As(ApiFactory.It);
        await DoAsync(app, hr, "CONTRACT_REVIEW");
        await DoAsync(app, app.As(Manager), "BUDDY_SELECT");
        await DoAsync(app, it, "ACCOUNT_SSO", new { companyEmail = CompanyEmail });
        await DoAsync(app, app.As("payroll.demo@example.com"), "PAYROLL_REGISTER");
        await DoAsync(app, hr, "DAY1_READINESS");
        await DoAsync(app, app.As(Manager), "SYSTEM_ACCESS_REQUEST");
        await DoAsync(app, app.As(Manager), "DESK_SETUP");
        foreach (var (code, team) in new[] { ("IT_NOTEBOOK", it), ("EMPLOYEE_BADGE", app.As("admin.demo@example.com")) })
        {
            var id = await TaskAsync(app, code);
            await OkAsync(team.PostAsync($"/api/tasks/{id}/start", null));
            await OkAsync(team.PostAsJsonAsync($"/api/tasks/{id}/ready-for-pickup",
                new { appointmentAt = "2027-02-01T10:00:00+07:00", pickupLocation = "ชั้น 4" }));
        }

        // ---- ช่วง 3: วันแรก ----
        At(app, 2, 1);
        me = await app.SignInNewHireAsync(PersonalEmail);
        await OkAsync(me.PostAsync("/api/me/check-in", null));
        await OkAsync(me.PostAsync($"/api/me/tasks/{await TaskAsync(app, "IT_NOTEBOOK")}/receive", null));
        await OkAsync(me.PostAsync($"/api/me/tasks/{await TaskAsync(app, "EMPLOYEE_BADGE")}/receive", null));
        await DoAsync(app, me, "DAY1_CHECK_IN");
        await DoAsync(app, app.As("training.demo@example.com"), "ORIENTATION");
        await DoAsync(app, app.As("admin.demo@example.com"), "FACE_SCAN");

        // ---- ช่วง 4: เดือนแรก (หลังวันที่ 7 ต้องเข้าด้วยอีเมลบริษัท) ----
        At(app, 3, 1);
        var sso = app.As(CompanyEmail);
        for (var week = 1; week <= 4; week++) await DoAsync(app, sso, $"TRAINING_WEEK_{week}");

        // ---- ช่วง 5: ทดลองงาน ----
        At(app, 5, 23);
        await RunSchedulerAsync(app);
        var planId = await app.PlanIdAsync(Id);
        var criteria = new[] { "งาน", "ทีม", "วินัย", "เรียนรู้" }.Select(name => new { name, score = 4 });
        var evaluation = (await app.As(Manager).PostAsJsonAsync($"/api/plans/{planId}/probation", new { criteria, result = "pass" })
            .ReadJsonAsync()).GetProperty("id").GetInt32();
        var confirmed = await hr.PostAsync($"/api/plans/{planId}/probation/{evaluation}/confirm", null).ReadJsonAsync();

        Assert.Equal("completed", confirmed.GetProperty("planStatus").GetString());
        Assert.Empty(confirmed.GetProperty("openMandatoryTasks").EnumerateArray());
        Assert.Equal(PlanStatus.Completed, await app.QueryAsync(db => db.OnboardingPlans.Where(p => p.Id == planId).Select(p => p.Status).SingleAsync()));

        // ---- audit_logs ต้องไม่มีข้อมูลส่วนบุคคลที่ห้ามเก็บ ----
        var audit = (await app.QueryAsync(db => db.AuditLogs.Select(a => new { a.ActorEmail, a.Before, a.After }).ToListAsync()))
            .Select(a => $"{a.ActorEmail} {a.Before} {a.After}").ToList();   // jsonb ต่อกันใน SQL ไม่ได้
        var cipher = await app.QueryAsync(db => db.NewHires.Where(n => n.ManpowerEmployeeId == Id).Select(n => n.NationalIdEncrypted).SingleAsync());
        var tokens = await app.QueryAsync(db => db.MagicLinkTokens.Select(t => t.TokenHash).ToListAsync());
        foreach (var secret in new[] { NationalId, Phone, PersonalEmail, cipher!, "plans/" }.Concat(tokens))
        {
            var leaked = audit.FirstOrDefault(row => row.Contains(secret, StringComparison.OrdinalIgnoreCase));
            Assert.True(leaked is null, $"audit_logs มีข้อมูลที่ห้ามเก็บ \"{secret}\": {leaked}");
        }
    }
}
