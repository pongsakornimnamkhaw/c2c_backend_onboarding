using System.Net;
using System.Text;
using System.Text.Json;
using FluentValidation;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Assistant;
using Onboarding.Application.Auth;
using Onboarding.Application.Outbox;
using Onboarding.Application.Pulse;
using Onboarding.Application.Security;
using Onboarding.Application.Support;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;
using Onboarding.Infrastructure.Assistant;
using Onboarding.Infrastructure.Persistence;
using Onboarding.Infrastructure.Persistence.Interceptors;

namespace Onboarding.UnitTests.BeA;

/// <summary>
/// ชุดทดสอบเจาะลึกทุกมิติของระบบ BE-A (A1–A6):
/// 1) RBAC, Scope Isolation, IDOR และ SSO Email Case-Insensitivity
/// 2) PDPA & AuditLog Runtime Proof (AuditLogInterceptor จริง)
/// 3) Input Boundary Lengths, XSS HTML-Encoding, SQLi/Regex Safety, Outbox Deduplication
/// 4) State Machine & Concurrent Race Condition (409 Conflict ไม่หลุด 500)
/// 5) Chatbot False-Positive / Cancelled-Plan / Blocked-Task / AI Security & Fallback
/// </summary>
public class BeAHardeningTests
{
    private static readonly FakeTimeProvider Clock = new(new DateTimeOffset(2026, 12, 29, 13, 30, 0, TimeSpan.FromHours(7)));

    private sealed class AuditedDbScope : IDisposable
    {
        private readonly SqliteConnection _connection;
        public FakeCurrentUser CurrentUser { get; }
        public OnboardingDbContext Db { get; }

        public AuditedDbScope(string? initialEmail = null)
        {
            CurrentUser = new FakeCurrentUser(initialEmail);
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();
            var interceptor = new AuditLogInterceptor(CurrentUser, Clock);
            var options = new DbContextOptionsBuilder<OnboardingDbContext>()
                .UseSqlite(_connection)
                .AddInterceptors(interceptor)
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

    private sealed class StubHttpHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            LastBody = request.Content is not null ? await request.Content.ReadAsStringAsync(cancellationToken) : null;
            return await handler(request);
        }
    }

    private sealed record SeededWorld(
        Team ItTeam,
        Team HrTeam,
        Team AdminTeam,
        OnboardingTemplate Template,
        NewHire HireA,
        NewHire HireB,
        OnboardingPlan PlanA,
        OnboardingPlan PlanB);

    private static SeededWorld SeedFullWorld(OnboardingDbContext db)
    {
        var itTeam = new Team { Code = "IT", Name = "ฝ่ายไอที" };
        var hrTeam = new Team { Code = "HR", Name = "ฝ่ายทรัพยากรบุคคล" };
        var adminTeam = new Team { Code = "ADMIN", Name = "ฝ่ายธุรการ" };
        db.Teams.AddRange(itTeam, hrTeam, adminTeam);

        var template = new OnboardingTemplate { Name = "แม่แบบพนักงานประจำ", EmploymentType = EmploymentType.Permanent, Version = 1, IsActive = true };
        db.OnboardingTemplates.Add(template);
        db.SaveChanges();

        db.TeamMembers.AddRange(
            new TeamMember { TeamId = itTeam.Id, EmployeeEmail = "it.staff@supalai.com" },
            new TeamMember { TeamId = adminTeam.Id, EmployeeEmail = "admin.staff@supalai.com" });

        db.UserRoles.AddRange(
            new UserRole { EmployeeEmail = "hr.hq@supalai.com", Role = Roles.Hr, ScopeId = "HQ" },
            new UserRole { EmployeeEmail = "hr.all@supalai.com", Role = Roles.Hr, ScopeId = "*" },
            new UserRole { EmployeeEmail = "tpl.admin@supalai.com", Role = Roles.TemplateAdmin, ScopeId = "*" });

        var hireA = new NewHire
        {
            ManpowerEmployeeId = "EMP-A",
            FirstNameTh = "สมชาย",
            LastNameTh = "ใจดี",
            PersonalEmail = "somchai@personal.test",
            CompanyEmail = "somchai@supalai.com",
            EmploymentType = EmploymentType.Permanent,
            StartDate = new DateOnly(2027, 1, 5),
            Department = "Engineering",
            WorkLocation = "HQ",
        };
        var hireB = new NewHire
        {
            ManpowerEmployeeId = "EMP-B",
            FirstNameTh = "สมหญิง",
            LastNameTh = "รักงาน",
            PersonalEmail = "somying@personal.test",
            EmploymentType = EmploymentType.Permanent,
            StartDate = new DateOnly(2027, 1, 5),
            Department = "Site",
            WorkLocation = "SITE-A",
        };
        db.NewHires.AddRange(hireA, hireB);
        db.SaveChanges();

        var planA = new OnboardingPlan
        {
            NewHireId = hireA.Id,
            TemplateId = template.Id,
            ScopeId = "HQ",
            ManagerEmail = "manager.hq@supalai.com",
            BuddyEmail = "buddy.hq@supalai.com",
            Status = PlanStatus.Active,
            Tasks =
            [
                new PlanTask
                {
                    TaskCode = "ACCOUNT_SSO",
                    Title = "เปิดบัญชีอีเมลบริษัท",
                    Stage = OnboardingStage.PreStart,
                    AssigneeType = AssigneeType.Team,
                    AssigneeTeamId = itTeam.Id,
                    DueDate = new DateOnly(2027, 1, 4),
                    Status = PlanTaskStatus.InProgress,
                    BlockedReason = "รอชื่ออังกฤษจาก HR",
                    BlockedWaitingTeamId = hrTeam.Id,
                    BlockedAt = Clock.GetUtcNow(),
                },
                new PlanTask
                {
                    TaskCode = "LAPTOP_DONE",
                    Title = "จัดเตรียมโน้ตบุ๊ก",
                    Stage = OnboardingStage.PreStart,
                    AssigneeType = AssigneeType.Team,
                    AssigneeTeamId = itTeam.Id,
                    DueDate = new DateOnly(2027, 1, 3),
                    Status = PlanTaskStatus.Done,
                },
            ],
        };
        var planB = new OnboardingPlan
        {
            NewHireId = hireB.Id,
            TemplateId = template.Id,
            ScopeId = "SITE-A",
            ManagerEmail = "manager.site@supalai.com",
            Status = PlanStatus.Active,
        };
        db.OnboardingPlans.AddRange(planA, planB);
        db.SaveChanges();

        return new SeededWorld(itTeam, hrTeam, adminTeam, template, hireA, hireB, planA, planB);
    }

    // =========================================================================
    // 1. RBAC, Scope Isolation, IDOR & Case-Insensitive SSO Auth
    // =========================================================================

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("manager.hq@supalai.com")]
    [InlineData("buddy.hq@supalai.com")]
    [InlineData("it.staff@supalai.com")]
    [InlineData("somchai@personal.test")]
    public async Task FaqService_blocks_all_non_hr_and_non_template_admin_roles(string? actorEmail)
    {
        using var scope = new TestDbScope();
        SeedFullWorld(scope.Db);
        var user = new FakeCurrentUser(actorEmail);
        var svc = new FaqService(scope.Db, new ScopeAuthorizer(scope.Db, user), user, Clock);

        await Assert.ThrowsAsync<ForbiddenException>(() => svc.ListAsync());
        await Assert.ThrowsAsync<ForbiddenException>(() => svc.CreateAsync(new FaqRequest("Q", "A", "k", null)));
        await Assert.ThrowsAsync<ForbiddenException>(() => svc.UpdateAsync(1, new FaqRequest("Q", "A", "k", null)));
        await Assert.ThrowsAsync<ForbiddenException>(() => svc.DeleteAsync(1));
    }

    [Fact]
    public async Task ScopeAuthorizer_matches_sso_email_case_insensitively_for_hr_and_template_admin()
    {
        using var scope = new TestDbScope();
        var world = SeedFullWorld(scope.Db);

        // พนักงาน HQ และ SITE-A ส่ง Pulse
        var userA = new FakeCurrentUser(world.HireA.PersonalEmail) { NewHireSessionId = world.HireA.Id };
        await new PulseService(scope.Db, new NewHireIdentity(scope.Db, userA), new ScopeAuthorizer(scope.Db, userA), Clock)
            .SubmitAsync(new SubmitPulseRequest(PulseMoment.Day1, 5, "ดีมาก", false));

        var userB = new FakeCurrentUser(world.HireB.PersonalEmail) { NewHireSessionId = world.HireB.Id };
        await new PulseService(scope.Db, new NewHireIdentity(scope.Db, userB), new ScopeAuthorizer(scope.Db, userB), Clock)
            .SubmitAsync(new SubmitPulseRequest(PulseMoment.Day1, 3, "พอใช้", true));

        // HR ล็อกอินผ่าน SSO ด้วยตัวพิมพ์ใหญ่ผสม -> ต้องเข้าดูและกรองตามขอบเขต HQ ได้
        var mixedCaseHr = new FakeCurrentUser("HR.HQ@SUPALAI.COM");
        var hrAuth = new ScopeAuthorizer(scope.Db, mixedCaseHr);
        var faqSvc = new FaqService(scope.Db, hrAuth, mixedCaseHr, Clock);
        var created = await faqSvc.CreateAsync(new FaqRequest("Q", "A", "k", world.ItTeam.Id));
        Assert.True(created.Id > 0);

        var hqPulses = await new PulseService(scope.Db, new NewHireIdentity(scope.Db, mixedCaseHr), hrAuth, Clock)
            .ListForHrAsync();
        Assert.Single(hqPulses);
        Assert.Equal("HQ", hqPulses[0].ScopeId);

        // HR wildcard (*) ต้องเห็นครบทั้ง HQ และ SITE-A
        var wildcardHr = new FakeCurrentUser("HR.ALL@SUPALAI.COM");
        var allPulses = await new PulseService(scope.Db, new NewHireIdentity(scope.Db, wildcardHr), new ScopeAuthorizer(scope.Db, wildcardHr), Clock)
            .ListForHrAsync();
        Assert.Equal(2, allPulses.Count);

        // TemplateAdmin ที่ไม่มี role HR ห้ามดู Pulse (ต้องได้ 403)
        var tplAdmin = new FakeCurrentUser("TPL.ADMIN@SUPALAI.COM");
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            new PulseService(scope.Db, new NewHireIdentity(scope.Db, tplAdmin), new ScopeAuthorizer(scope.Db, tplAdmin), Clock)
                .ListForHrAsync());
    }

    [Fact]
    public async Task Cross_user_idor_isolation_keeps_support_requests_and_pulses_private_per_employee()
    {
        using var scope = new TestDbScope();
        var world = SeedFullWorld(scope.Db);

        var userA = new FakeCurrentUser(world.HireA.PersonalEmail) { NewHireSessionId = world.HireA.Id };
        var userB = new FakeCurrentUser(world.HireB.PersonalEmail) { NewHireSessionId = world.HireB.Id };

        var supA = new SupportRequestService(scope.Db, new NewHireIdentity(scope.Db, userA), new ScopeAuthorizer(scope.Db, userA), new OutboxService(scope.Db, Clock), Clock);
        var supB = new SupportRequestService(scope.Db, new NewHireIdentity(scope.Db, userB), new ScopeAuthorizer(scope.Db, userB), new OutboxService(scope.Db, Clock), Clock);

        await supA.CreateAsync(new CreateSupportRequest(world.ItTeam.Id, "เรื่องของ A", "รายละเอียดของ A"));
        Assert.Single(await supA.ListMineAsync());
        Assert.Empty(await supB.ListMineAsync());

        var pulseA = new PulseService(scope.Db, new NewHireIdentity(scope.Db, userA), new ScopeAuthorizer(scope.Db, userA), Clock);
        var pulseB = new PulseService(scope.Db, new NewHireIdentity(scope.Db, userB), new ScopeAuthorizer(scope.Db, userB), Clock);

        await pulseA.SubmitAsync(new SubmitPulseRequest(PulseMoment.Day7, 4, "ความลับของ A", false));
        Assert.Single(await pulseA.ListMineAsync());
        Assert.Empty(await pulseB.ListMineAsync());

        // พนักงานภายในที่ไม่ได้เป็น NewHire เรียก endpoint /api/me/* ต้องได้ 403
        var staff = new FakeCurrentUser("manager.hq@supalai.com");
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            new AssistantService(scope.Db, new NewHireIdentity(scope.Db, staff)).AskAsync("ทดสอบ"));
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            new PulseService(scope.Db, new NewHireIdentity(scope.Db, staff), new ScopeAuthorizer(scope.Db, staff), Clock)
                .SubmitAsync(new SubmitPulseRequest(PulseMoment.Day1, 3, null, false)));
    }

    // =========================================================================
    // 2. PDPA & AuditLog Runtime Verification (Real AuditLogInterceptor)
    // =========================================================================

    [Fact]
    public async Task Runtime_audit_interceptor_logs_faq_but_never_logs_support_requests_or_pulse_responses()
    {
        using var scope = new AuditedDbScope("hr.hq@supalai.com");
        var world = SeedFullWorld(scope.Db);

        // ล้าง audit logs จากขั้นตอน Seed
        scope.Db.AuditLogs.RemoveRange(scope.Db.AuditLogs);
        await scope.Db.SaveChangesAsync();

        // 1) HR สร้าง/แก้ไข/ลบ FAQ -> ต้องบันทึกใน audit_logs
        var faqSvc = new FaqService(scope.Db, new ScopeAuthorizer(scope.Db, scope.CurrentUser), scope.CurrentUser, Clock);
        var faq = await faqSvc.CreateAsync(new FaqRequest("Q1", "A1", "k1", world.ItTeam.Id));
        await faqSvc.UpdateAsync(faq.Id, new FaqRequest("Q1-edit", "A1-edit", "k1", world.ItTeam.Id));
        await faqSvc.DeleteAsync(faq.Id);

        var faqLogs = await scope.Db.AuditLogs.Where(a => a.Entity == "faq_entries").ToListAsync();
        Assert.Equal(3, faqLogs.Count);

        // 2) พนักงานสร้าง SupportRequest + IT รับเรื่องและปิด -> ห้ามมีแถวของ support_requests ใน audit_logs
        scope.CurrentUser.Email = world.HireA.PersonalEmail;
        scope.CurrentUser.NewHireSessionId = world.HireA.Id;
        var supEmp = new SupportRequestService(scope.Db, new NewHireIdentity(scope.Db, scope.CurrentUser), new ScopeAuthorizer(scope.Db, scope.CurrentUser), new OutboxService(scope.Db, Clock), Clock);
        var req = await supEmp.CreateAsync(new CreateSupportRequest(world.ItTeam.Id, "ปัญหาส่วนตัว", "ข้อความอ่อนไหวห้ามลง audit"));

        scope.CurrentUser.Email = "IT.STAFF@SUPALAI.COM";
        scope.CurrentUser.NewHireSessionId = null;
        var supIt = new SupportRequestService(scope.Db, new NewHireIdentity(scope.Db, scope.CurrentUser), new ScopeAuthorizer(scope.Db, scope.CurrentUser), new OutboxService(scope.Db, Clock), Clock);
        await supIt.StartAsync(req.Id);
        await supIt.ResolveAsync(req.Id, new ResolveSupportRequest("แก้ไขให้เรียบร้อย"));

        // 3) พนักงานส่ง Pulse -> ห้ามมีแถวของ pulse_responses ใน audit_logs
        scope.CurrentUser.Email = world.HireA.PersonalEmail;
        scope.CurrentUser.NewHireSessionId = world.HireA.Id;
        var pulseSvc = new PulseService(scope.Db, new NewHireIdentity(scope.Db, scope.CurrentUser), new ScopeAuthorizer(scope.Db, scope.CurrentUser), Clock);
        await pulseSvc.SubmitAsync(new SubmitPulseRequest(PulseMoment.Day30, 2, "ความรู้สึกส่วนตัวห้ามลง audit", true));

        Assert.Empty(await scope.Db.AuditLogs.Where(a => a.Entity == "support_requests").ToListAsync());
        Assert.Empty(await scope.Db.AuditLogs.Where(a => a.Entity == "pulse_responses").ToListAsync());
        var allAfter = await scope.Db.AuditLogs.Select(a => a.After ?? "").ToListAsync();
        Assert.All(allAfter, json =>
        {
            Assert.DoesNotContain("ข้อความอ่อนไหว", json);
            Assert.DoesNotContain("ความรู้สึกส่วนตัว", json);
        });
    }

    // =========================================================================
    // 3. Input Length Boundaries, XSS Encoding, SQLi Safety & Email Dedupe
    // =========================================================================

    [Fact]
    public async Task Enforces_exact_max_length_boundaries_across_all_bea_services()
    {
        using var scope = new TestDbScope();
        var world = SeedFullWorld(scope.Db);

        // FAQ limits: Question 500, Answer 4000, Keywords 500
        var hr = new FakeCurrentUser("hr.hq@supalai.com");
        var faqSvc = new FaqService(scope.Db, new ScopeAuthorizer(scope.Db, hr), hr, Clock);
        var okFaq = await faqSvc.CreateAsync(new FaqRequest(
            new string('ก', FaqService.MaxQuestionLength),
            new string('ข', FaqService.MaxAnswerLength),
            new string('ค', FaqService.MaxKeywordsLength),
            null));
        Assert.True(okFaq.Id > 0);
        await Assert.ThrowsAsync<ValidationException>(() => faqSvc.CreateAsync(new FaqRequest(new string('ก', FaqService.MaxQuestionLength + 1), "A", "", null)));
        await Assert.ThrowsAsync<ValidationException>(() => faqSvc.CreateAsync(new FaqRequest("Q", new string('ข', FaqService.MaxAnswerLength + 1), "", null)));
        await Assert.ThrowsAsync<ValidationException>(() => faqSvc.CreateAsync(new FaqRequest("Q", "A", new string('ค', FaqService.MaxKeywordsLength + 1), null)));

        // Assistant limit: Question 500
        var emp = new FakeCurrentUser(world.HireA.PersonalEmail) { NewHireSessionId = world.HireA.Id };
        var bot = new AssistantService(scope.Db, new NewHireIdentity(scope.Db, emp));
        var okAsk = await bot.AskAsync(new string('a', AssistantService.MaxQuestionLength));
        Assert.NotNull(okAsk);
        await Assert.ThrowsAsync<ValidationException>(() => bot.AskAsync(new string('a', AssistantService.MaxQuestionLength + 1)));

        // SupportRequest limits: Topic 200, Detail 2000, Note 2000
        var supEmp = new SupportRequestService(scope.Db, new NewHireIdentity(scope.Db, emp), new ScopeAuthorizer(scope.Db, emp), new OutboxService(scope.Db, Clock), Clock);
        var okReq = await supEmp.CreateAsync(new CreateSupportRequest(world.ItTeam.Id, new string('t', SupportRequestService.MaxTopicLength), new string('d', SupportRequestService.MaxDetailLength)));
        await Assert.ThrowsAsync<ValidationException>(() => supEmp.CreateAsync(new CreateSupportRequest(world.ItTeam.Id, new string('t', SupportRequestService.MaxTopicLength + 1), "d")));
        await Assert.ThrowsAsync<ValidationException>(() => supEmp.CreateAsync(new CreateSupportRequest(world.ItTeam.Id, "t", new string('d', SupportRequestService.MaxDetailLength + 1))));

        var it = new FakeCurrentUser("it.staff@supalai.com");
        var supIt = new SupportRequestService(scope.Db, new NewHireIdentity(scope.Db, it), new ScopeAuthorizer(scope.Db, it), new OutboxService(scope.Db, Clock), Clock);
        await Assert.ThrowsAsync<ValidationException>(() => supIt.ResolveAsync(okReq.Id, new ResolveSupportRequest(new string('n', SupportRequestService.MaxNoteLength + 1))));
        var resolved = await supIt.ResolveAsync(okReq.Id, new ResolveSupportRequest(new string('n', SupportRequestService.MaxNoteLength)));
        Assert.Equal(SupportRequestStatus.Resolved, resolved.Status);

        // Pulse limit: Comment 1000
        var pulseSvc = new PulseService(scope.Db, new NewHireIdentity(scope.Db, emp), new ScopeAuthorizer(scope.Db, emp), Clock);
        await Assert.ThrowsAsync<ValidationException>(() =>
            pulseSvc.SubmitAsync(new SubmitPulseRequest(PulseMoment.Day1, 5, new string('c', PulseService.MaxCommentLength + 1), false)));
        var okPulse = await pulseSvc.SubmitAsync(new SubmitPulseRequest(PulseMoment.Day1, 5, new string('c', PulseService.MaxCommentLength), false));
        Assert.Equal(PulseService.MaxCommentLength, okPulse.Comment?.Length);
    }

    [Fact]
    public async Task SupportRequest_html_encodes_xss_in_emails_and_deduplicates_team_recipients()
    {
        using var scope = new TestDbScope();
        var world = SeedFullWorld(scope.Db);

        // เพิ่มสมาชิกอีเมลซ้ำต่างตัวพิมพ์ใหญ่-เล็กในทีม IT
        scope.Db.TeamMembers.Add(new TeamMember { TeamId = world.ItTeam.Id, EmployeeEmail = "IT.STAFF@SUPALAI.COM" });
        await scope.Db.SaveChangesAsync();

        var emp = new FakeCurrentUser(world.HireA.PersonalEmail) { NewHireSessionId = world.HireA.Id };
        var supEmp = new SupportRequestService(scope.Db, new NewHireIdentity(scope.Db, emp), new ScopeAuthorizer(scope.Db, emp), new OutboxService(scope.Db, Clock), Clock);
        var created = await supEmp.CreateAsync(new CreateSupportRequest(
            world.ItTeam.Id,
            "<script>alert('topic')</script>",
            "<img src=x onerror=alert(1)> & detail"));

        // ต้องส่งอีเมลให้ it.staff@supalai.com แค่ 1 ฉบับ (ไม่ซ้ำ) และ escape HTML ครบ
        var openedEmails = scope.Db.OutboxMessages.Where(m => m.Type == OutboxTypes.Email).ToList();
        Assert.Single(openedEmails);
        var openedPayload = JsonSerializer.Deserialize<EmailOutboxPayload>(openedEmails[0].Payload, JsonSerializerOptions.Web)!;
        Assert.DoesNotContain("<script>", openedPayload.HtmlBody);
        Assert.DoesNotContain("<img", openedPayload.HtmlBody);
        Assert.Contains("&lt;script&gt;", openedPayload.HtmlBody);

        var it = new FakeCurrentUser("it.staff@supalai.com");
        var supIt = new SupportRequestService(scope.Db, new NewHireIdentity(scope.Db, it), new ScopeAuthorizer(scope.Db, it), new OutboxService(scope.Db, Clock), Clock);
        await supIt.ResolveAsync(created.Id, new ResolveSupportRequest("<b>แก้แล้ว</b><script>bad()</script>"));

        var resolvedEmail = scope.Db.OutboxMessages.Single(m => m.DedupeKey == $"support-resolved:{created.Id}");
        var resolvedPayload = JsonSerializer.Deserialize<EmailOutboxPayload>(resolvedEmail.Payload, JsonSerializerOptions.Web)!;
        Assert.DoesNotContain("<script>", resolvedPayload.HtmlBody);
        Assert.Contains("&lt;script&gt;bad()&lt;/script&gt;", resolvedPayload.HtmlBody);
    }

    // =========================================================================
    // 4. State Machine & Concurrency / Race Condition Safety
    // =========================================================================

    [Fact]
    public async Task SupportRequest_enforces_valid_state_transitions_and_blocks_invalid_ones()
    {
        using var scope = new TestDbScope();
        var world = SeedFullWorld(scope.Db);

        var emp = new FakeCurrentUser(world.HireA.PersonalEmail) { NewHireSessionId = world.HireA.Id };
        var supEmp = new SupportRequestService(scope.Db, new NewHireIdentity(scope.Db, emp), new ScopeAuthorizer(scope.Db, emp), new OutboxService(scope.Db, Clock), Clock);
        var it = new FakeCurrentUser("it.staff@supalai.com");
        var supIt = new SupportRequestService(scope.Db, new NewHireIdentity(scope.Db, it), new ScopeAuthorizer(scope.Db, it), new OutboxService(scope.Db, Clock), Clock);

        // 1) Open -> InProgress -> Start ซ้ำต้องพัง (DomainException) -> Resolve -> Start/Resolve ซ้ำต้องพัง
        var r1 = await supEmp.CreateAsync(new CreateSupportRequest(world.ItTeam.Id, "T1", "D1"));
        await supIt.StartAsync(r1.Id);
        await Assert.ThrowsAsync<DomainException>(() => supIt.StartAsync(r1.Id));
        await supIt.ResolveAsync(r1.Id, new ResolveSupportRequest("เสร็จแล้ว"));
        await Assert.ThrowsAsync<DomainException>(() => supIt.StartAsync(r1.Id));
        await Assert.ThrowsAsync<DomainException>(() => supIt.ResolveAsync(r1.Id, new ResolveSupportRequest("ปิดซ้ำ")));

        // 2) Open -> Resolve โดยตรง (ข้าม Start) ต้องทำได้ และตั้ง StartedAt + ResolvedAt ครบ
        var r2 = await supEmp.CreateAsync(new CreateSupportRequest(world.ItTeam.Id, "T2", "D2"));
        var directResolved = await supIt.ResolveAsync(r2.Id, new ResolveSupportRequest("แก้ไขทันที"));
        Assert.Equal(SupportRequestStatus.Resolved, directResolved.Status);
        Assert.NotNull(directResolved.StartedAt);
        Assert.NotNull(directResolved.ResolvedAt);
    }

    [Fact]
    public async Task PulseService_allows_all_5_distinct_moments_and_returns_conflict_on_duplicate()
    {
        using var scope = new TestDbScope();
        var world = SeedFullWorld(scope.Db);
        var emp = new FakeCurrentUser(world.HireA.PersonalEmail) { NewHireSessionId = world.HireA.Id };
        var svc = new PulseService(scope.Db, new NewHireIdentity(scope.Db, emp), new ScopeAuthorizer(scope.Db, emp), Clock);

        foreach (var moment in Enum.GetValues<PulseMoment>())
        {
            var res = await svc.SubmitAsync(new SubmitPulseRequest(moment, 4, $"รอบ {moment}", false));
            Assert.Equal(moment, res.Moment);
        }

        Assert.Equal(5, (await svc.ListMineAsync()).Count);
        await Assert.ThrowsAsync<ConflictException>(() =>
            svc.SubmitAsync(new SubmitPulseRequest(PulseMoment.Day45, 5, "ซ้ำ", false)));
    }

    private sealed class RaceInjectingDbContext(OnboardingDbContext inner, Action beforeSave) : IOnboardingDbContext
    {
        public DbSet<NewHire> NewHires => inner.NewHires;
        public DbSet<OnboardingPlan> OnboardingPlans => inner.OnboardingPlans;
        public DbSet<PlanTask> PlanTasks => inner.PlanTasks;
        public DbSet<OnboardingTemplate> OnboardingTemplates => inner.OnboardingTemplates;
        public DbSet<TemplateTask> TemplateTasks => inner.TemplateTasks;
        public DbSet<TemplateTaskRule> TemplateTaskRules => inner.TemplateTaskRules;
        public DbSet<InboundEvent> InboundEvents => inner.InboundEvents;
        public DbSet<UserRole> UserRoles => inner.UserRoles;
        public DbSet<Team> Teams => inner.Teams;
        public DbSet<TeamMember> TeamMembers => inner.TeamMembers;
        public DbSet<BenefitRule> BenefitRules => inner.BenefitRules;
        public DbSet<FirstDayInfo> FirstDayInfos => inner.FirstDayInfos;
        public DbSet<Document> Documents => inner.Documents;
        public DbSet<Handover> Handovers => inner.Handovers;
        public DbSet<ProbationEvaluation> ProbationEvaluations => inner.ProbationEvaluations;
        public DbSet<ProgressReview> ProgressReviews => inner.ProgressReviews;
        public DbSet<MagicLinkToken> MagicLinkTokens => inner.MagicLinkTokens;
        public DbSet<OutboxMessage> OutboxMessages => inner.OutboxMessages;
        public DbSet<AuditLog> AuditLogs => inner.AuditLogs;
        public DbSet<FaqEntry> FaqEntries => inner.FaqEntries;
        public DbSet<SupportRequest> SupportRequests => inner.SupportRequests;
        public DbSet<PulseResponse> PulseResponses => inner.PulseResponses;

        public Task<int> SaveChangesAsync(CancellationToken ct = default)
        {
            beforeSave();
            return inner.SaveChangesAsync(ct);
        }
    }

    [Fact]
    public async Task PulseService_converts_concurrent_unique_constraint_race_into_conflict_instead_of_500()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<OnboardingDbContext>().UseSqlite(conn).Options;
        using var db1 = new OnboardingDbContext(options);
        db1.Database.EnsureCreated();
        var world = SeedFullWorld(db1);

        // จำลอง Request A insert สำเร็จทันทีหลัง Request B ผ่านการเช็ก AnyAsync (race window จริง)
        var injected = false;
        using var db2 = new OnboardingDbContext(options);
        var racingDb = new RaceInjectingDbContext(db2, () =>
        {
            if (injected) return;
            injected = true;
            db1.PulseResponses.Add(new PulseResponse
            {
                PlanId = world.PlanA.Id,
                Moment = PulseMoment.Day90,
                Mood = 5,
                SubmittedAt = Clock.GetUtcNow(),
            });
            db1.SaveChanges();
        });

        var emp = new FakeCurrentUser(world.HireA.PersonalEmail) { NewHireSessionId = world.HireA.Id };
        var svc = new PulseService(racingDb, new NewHireIdentity(racingDb, emp), new ScopeAuthorizer(racingDb, emp), Clock);

        await Assert.ThrowsAsync<ConflictException>(() =>
            svc.SubmitAsync(new SubmitPulseRequest(PulseMoment.Day90, 4, "ส่งชนกันพร้อมกัน", false)));
    }

    // =========================================================================
    // 5. Chatbot Accuracy, False-Positive Prevention & AI Security
    // =========================================================================

    [Fact]
    public async Task Chatbot_routes_leave_policy_to_hr_faq_instead_of_benefit_rules_and_handles_blocked_tasks_and_sqli()
    {
        using var scope = new TestDbScope();
        var world = SeedFullWorld(scope.Db);

        scope.Db.BenefitRules.Add(new BenefitRule
        {
            Name = "ประกันสุขภาพกลุ่ม",
            EmploymentType = EmploymentType.Permanent,
            EligibleAfterDays = 119,
        });
        scope.Db.FaqEntries.Add(new FaqEntry
        {
            Question = "นโยบายการลาพักร้อนและลากิจ",
            Answer = "พนักงานประจำมีสิทธิ์ลาพักร้อน 6 วันต่อปีหลังผ่านทดลองงาน",
            Keywords = "วันลา,ลาพักร้อน,ลากิจ",
            TeamId = world.HrTeam.Id,
            IsPublished = true,
            IsSampleData = true,
        });
        await scope.Db.SaveChangesAsync();

        var emp = new FakeCurrentUser(world.HireA.PersonalEmail) { NewHireSessionId = world.HireA.Id };
        var bot = new AssistantService(scope.Db, new NewHireIdentity(scope.Db, emp));

        // 1) ถามเรื่องวันลา -> ต้องตอบจาก FAQ การลา ไม่ใช่ไปดึงประกันสุขภาพจาก BenefitRules
        var leaveRes = await bot.AskAsync("ขอวันลาพักร้อนได้กี่วัน");
        Assert.Equal("answer", leaveRes.Kind);
        Assert.Equal("faq", leaveRes.Source);
        Assert.Contains("ลาพักร้อน 6 วันต่อปี", leaveRes.Text);
        Assert.True(leaveRes.IsSampleData);

        // 2) ถาม "งานค้าง" -> ต้องแสดงเฉพาะงานที่ยังไม่จบ (ไม่แสดง LAPTOP_DONE) พร้อมเหตุผลที่ติดและฝ่ายที่รอ
        var pendingRes = await bot.AskAsync("ตอนนี้มีงานค้างอะไรบ้าง");
        Assert.Equal("answer", pendingRes.Kind);
        Assert.Contains("เปิดบัญชีอีเมลบริษัท", pendingRes.Text);
        Assert.Contains("รอชื่ออังกฤษจาก HR", pendingRes.Text);
        Assert.Contains("รอฝ่ายทรัพยากรบุคคล", pendingRes.Text);
        Assert.DoesNotContain("จัดเตรียมโน้ตบุ๊ก", pendingRes.Text);

        // 3) SQLi & Regex metacharacters -> ไม่ crash และคืน unknown
        var sqliRes = await bot.AskAsync("' OR 1=1 -- .*+?^${}()|[]\\");
        Assert.Equal("unknown", sqliRes.Kind);
    }

    [Fact]
    public async Task Chatbot_still_answers_published_faq_when_employee_has_no_active_plan()
    {
        using var scope = new TestDbScope();
        var world = SeedFullWorld(scope.Db);
        world.PlanA.Status = PlanStatus.Cancelled;
        scope.Db.FaqEntries.Add(new FaqEntry
        {
            Question = "เบอร์ติดต่อแผนกบุคคล",
            Answer = "โทร 02-000-0000 ต่อ 101",
            Keywords = "เบอร์ติดต่อ,โทรหา HR",
            TeamId = world.HrTeam.Id,
            IsPublished = true,
        });
        await scope.Db.SaveChangesAsync();

        var emp = new FakeCurrentUser(world.HireA.PersonalEmail) { NewHireSessionId = world.HireA.Id };
        var bot = new AssistantService(scope.Db, new NewHireIdentity(scope.Db, emp));

        var faqRes = await bot.AskAsync("ขอเบอร์ติดต่อ HR หน่อย");
        Assert.Equal("answer", faqRes.Kind);
        Assert.Contains("02-000-0000", faqRes.Text);

        var unknownRes = await bot.AskAsync("เรื่องที่ไม่มีในระบบเลย");
        Assert.Equal("unknown", unknownRes.Kind);
    }

    [Fact]
    public async Task AiMatcher_rejects_non_http_scheme_handles_empty_choices_markdown_json_rate_limit_and_sends_zero_pii()
    {
        var candidates = new[] { new FaqCandidate(7, "การเบิกค่าเดินทาง", "ค่าเดินทาง") };

        // 1) Invalid URI scheme (SSRF guard) -> ไม่ยิง HTTP
        var badSchemeHandler = new StubHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        var badSchemeMatcher = new OpenAiCompatibleFaqMatcher(
            new HttpClient(badSchemeHandler),
            Options.Create(new AssistantAiOptions { Enabled = true, BaseUrl = "file:///etc/passwd", Model = "m" }),
            NullLogger<OpenAiCompatibleFaqMatcher>.Instance);
        Assert.Null(await badSchemeMatcher.PickFaqIdAsync("Q", candidates));
        Assert.Equal(0, badSchemeHandler.CallCount);

        // 2) Empty choices array -> คืน null ไม่ crash
        var emptyChoicesHandler = new StubHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"choices":[]}""", Encoding.UTF8, "application/json"),
        }));
        var opts = Options.Create(new AssistantAiOptions { Enabled = true, BaseUrl = "https://ai.example/v1", ApiKey = "k", Model = "m" });
        Assert.Null(await new OpenAiCompatibleFaqMatcher(new HttpClient(emptyChoicesHandler), opts, NullLogger<OpenAiCompatibleFaqMatcher>.Instance)
            .PickFaqIdAsync("Q", candidates));

        // 3) Markdown fenced JSON ```json { "faqId": 7 } ``` -> parse ได้ และตรวจว่าไม่มี PII + มี prompt-injection defense
        var fencedJson = """{"choices":[{"message":{"content":"```json\n{\"faqId\": 7}\n```"}}]}""";
        var fencedHandler = new StubHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(fencedJson, Encoding.UTF8, "application/json"),
        }));
        var picked = await new OpenAiCompatibleFaqMatcher(new HttpClient(fencedHandler), opts, NullLogger<OpenAiCompatibleFaqMatcher>.Instance)
            .PickFaqIdAsync("ไปทำงานต่างจังหวัดเบิกค่ารถได้ไหม", candidates);
        Assert.Equal(7, picked);
        Assert.Contains("untrusted data", fencedHandler.LastBody);
        Assert.DoesNotContain("somchai@personal.test", fencedHandler.LastBody);

        // 4) Negative / zero faqId -> คืน null
        var zeroIdHandler = new StubHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"choices":[{"message":{"content":"{\"faqId\": 0}"}}]}""", Encoding.UTF8, "application/json"),
        }));
        Assert.Null(await new OpenAiCompatibleFaqMatcher(new HttpClient(zeroIdHandler), opts, NullLogger<OpenAiCompatibleFaqMatcher>.Instance)
            .PickFaqIdAsync("Q", candidates));

        // 5) HTTP 429 rate limit -> คืน null
        var rateLimitHandler = new StubHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)));
        Assert.Null(await new OpenAiCompatibleFaqMatcher(new HttpClient(rateLimitHandler), opts, NullLogger<OpenAiCompatibleFaqMatcher>.Instance)
            .PickFaqIdAsync("Q", candidates));
    }
}
