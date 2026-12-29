using System.Text.Json;
using FluentValidation;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auditing;
using Onboarding.Application.Auth;
using Onboarding.Application.Integrations;
using Onboarding.Application.Outbox;
using Onboarding.Application.Plans;
using Onboarding.Application.Probation;
using Onboarding.Application.Security;
using Onboarding.Application.Tasks;
using Onboarding.Application.Templates;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;
using Onboarding.Infrastructure.Persistence;
using Onboarding.UnitTests.DevB;

namespace Onboarding.UnitTests.Regression;

/// <summary>Regression tests สำหรับบั๊กทั้ง 7 จุดในระบบ Core และ BE-B</summary>
public class BackendBugfixRegressionTests
{
    private static readonly DateTimeOffset Now = new(2027, 5, 25, 2, 0, 0, TimeSpan.Zero);

    // =========================================================================
    // Bug #1: Plans / PlanTaskEditor / PlanGenerator ไม่เปิดเผย resource ที่ไม่มีสิทธิ์
    // =========================================================================

    [Fact]
    public async Task PlanTaskEditor_and_PlanGenerator_refuse_unauthorized_callers_with_403_for_both_existing_and_missing_plans()
    {
        using var w = new World();
        w.As(World.It); // IT ไม่ใช่ HR และไม่ใช่ Manager ของแผน
        var auth = new ScopeAuthorizer(w.Db, w.User);
        var audit = new AuditTrail(w.Db, w.User, w.Time);
        var editor = new PlanTaskEditor(w.Db, auth, audit);
        var generator = new PlanGenerator(w.Db, auth, audit);

        var addReq = new AddPlanTaskRequest(
            "EXTRA", "งานเสริม", null, OnboardingStage.FirstDay, null,
            AssigneeType.Manager, null, null, World.Start, false, false, true, false, false, null);

        await Assert.ThrowsAsync<ForbiddenException>(() => editor.AddTaskAsync(w.Plan.Id, addReq));
        await Assert.ThrowsAsync<ForbiddenException>(() => editor.AddTaskAsync(999999, addReq));
        await Assert.ThrowsAsync<ForbiddenException>(() => editor.UpdateTaskAsync(999999, 1, new UpdatePlanTaskRequest("x", null, null, null, null, null, "")));
        await Assert.ThrowsAsync<ForbiddenException>(() => editor.DeleteTaskAsync(999999, 1, ""));
        await Assert.ThrowsAsync<ForbiddenException>(() => generator.RegenerateAsync(w.Plan.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => generator.RegenerateAsync(999999));

        // แม้แผนปิดแล้ว ผู้ไม่มีสิทธิ์ต้องได้ ForbiddenException (ไม่เปิดเผยว่าแผนปิดแล้วเป็น 422)
        w.Plan.Status = PlanStatus.Completed;
        await w.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => editor.AddTaskAsync(w.Plan.Id, addReq));
    }

    // =========================================================================
    // Bug #2: Null / Whitespace Input Validation (กัน 500 NullReferenceException & ค่าว่าง)
    // =========================================================================

    [Fact]
    public async Task MasterData_and_Plans_reject_null_or_blank_inputs_with_validation_exception()
    {
        using var w = new World();
        w.Db.UserRoles.Add(new UserRole { EmployeeEmail = World.Hr, Role = Roles.TemplateAdmin, ScopeId = "*" });
        await w.Db.SaveChangesAsync();

        w.As(World.Hr);
        var auth = new ScopeAuthorizer(w.Db, w.User);
        var audit = new AuditTrail(w.Db, w.User, w.Time);
        var teams = new TeamRoleService(w.Db, auth);
        var benefits = new BenefitRuleService(w.Db, auth);
        var templates = new TemplateService(w.Db, auth, audit);
        var editor = new PlanTaskEditor(w.Db, auth, audit);

        await Assert.ThrowsAsync<ValidationException>(() => teams.CreateTeamAsync(new TeamRequest("   ", "   ")));
        await Assert.ThrowsAsync<ValidationException>(() => teams.CreateTeamAsync(new TeamRequest(null!, null!)));
        await Assert.ThrowsAsync<ValidationException>(() => teams.AddMemberAsync(w.ItTeam.Id, "   "));
        await Assert.ThrowsAsync<ValidationException>(() => teams.RemoveMemberAsync(w.ItTeam.Id, null!));
        await Assert.ThrowsAsync<ValidationException>(() => teams.GrantRoleAsync(new UserRoleRequest(null!, null!, null!)));

        await Assert.ThrowsAsync<ValidationException>(() => benefits.CreateAsync(new BenefitRuleRequest(null!, EmploymentType.Permanent, 0, null)));
        await Assert.ThrowsAsync<ValidationException>(() => benefits.CreateAsync(new BenefitRuleRequest("  ", EmploymentType.Permanent, 0, null)));

        await Assert.ThrowsAsync<ValidationException>(() => templates.CreateVersionAsync(
            new CreateTemplateVersionRequest("  ", EmploymentType.Permanent, false, null, false, [])));
        await Assert.ThrowsAsync<ValidationException>(() => templates.CreateVersionAsync(
            new CreateTemplateVersionRequest("Valid", EmploymentType.Permanent, false, null, false, null!)));

        await Assert.ThrowsAsync<ValidationException>(() => editor.AddTaskAsync(w.Plan.Id, new AddPlanTaskRequest(
            null!, null!, null, OnboardingStage.FirstDay, null,
            AssigneeType.Manager, null, null, World.Start, false, false, true, false, false, null)));
    }

    [Fact]
    public async Task ManpowerEventHandler_rejects_null_employee_or_missing_required_fields_with_validation_exception()
    {
        using var scope = new TestDbScope();
        var time = new FakeTimeProvider(Now);
        var user = new FakeCurrentUser("integration:manpower");
        var auth = new ScopeAuthorizer(scope.Db, user);
        var audit = new AuditTrail(scope.Db, user, time);
        var handler = new ManpowerEventHandler(
            scope.Db,
            new FakeNationalIdEncryptor(),
            new PlanGenerator(scope.Db, auth, audit),
            new PlanRescheduler(scope.Db, audit),
            new PlanCancellation(scope.Db, time, audit),
            time);

        await Assert.ThrowsAsync<ValidationException>(() => handler.HandleAsync(
            new ManpowerInboundEvent("evt-null-emp", InboundEventTypes.Accepted, Now, null!)));

        await Assert.ThrowsAsync<ValidationException>(() => handler.HandleAsync(
            new ManpowerInboundEvent("evt-empty-id", InboundEventTypes.Accepted, Now,
                new ManpowerEmployeePayload("  ", null, "สมชาย", "ใจดี", null, null, null, null, null,
                    EmploymentType.Permanent, new DateOnly(2027, 2, 1), null, null, null, null, null, null, null))));

        await Assert.ThrowsAsync<ValidationException>(() => handler.HandleAsync(
            new ManpowerInboundEvent("evt-empty-name", InboundEventTypes.Accepted, Now,
                new ManpowerEmployeePayload("EMP-1", null, null!, "ใจดี", null, null, null, null, null,
                    EmploymentType.Permanent, new DateOnly(2027, 2, 1), null, null, null, null, null, null, null))));
    }

    // =========================================================================
    // Bug #4: ProbationService บังคับช่วงคะแนน 1–5 และไม่ให้ชื่อหัวข้อซ้ำ
    // =========================================================================

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(6)]
    [InlineData(999)]
    public async Task ProbationService_rejects_scores_outside_1_to_5(int badScore)
    {
        using var w = new World();
        ProbationCriterion[] criteria =
        [
            new("งาน", badScore, null),
            new("ทีม", 4, null),
            new("วินัย", 4, null),
            new("เรียนรู้", 4, null),
        ];

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            w.As(World.Manager).Probation.SubmitAsync(w.Plan.Id, criteria, ProbationResult.Pass, null, null));

        Assert.Equal("criteria", ex.Errors.Single().PropertyName);
        Assert.Empty(w.Db.ProbationEvaluations);
    }

    [Fact]
    public async Task ProbationService_rejects_duplicate_criterion_names()
    {
        using var w = new World();
        ProbationCriterion[] criteria =
        [
            new("งาน", 4, null),
            new("งาน", 4, null),
            new("วินัย", 4, null),
            new("เรียนรู้", 4, null),
        ];

        await Assert.ThrowsAsync<ValidationException>(() =>
            w.As(World.Manager).Probation.SubmitAsync(w.Plan.Id, criteria, ProbationResult.Pass, null, null));
    }

    // =========================================================================
    // Bug #5: ProgressReviewService แปลง concurrent unique constraint race เป็น 409 Conflict
    // =========================================================================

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
    public async Task ProgressReviewService_converts_concurrent_unique_constraint_race_into_conflict_409()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<OnboardingDbContext>().UseSqlite(conn).Options;
        using var db1 = new OnboardingDbContext(options);
        db1.Database.EnsureCreated();

        var hire = new NewHire
        {
            ManpowerEmployeeId = "EMP-RACE",
            FirstNameTh = "ฟ้า",
            LastNameTh = "ทดสอบ",
            PersonalEmail = "fah.race@personal.test",
            EmploymentType = EmploymentType.Permanent,
            StartDate = new DateOnly(2027, 2, 1),
        };
        var plan = new OnboardingPlan
        {
            NewHire = hire,
            Status = PlanStatus.Active,
            ScopeId = "HQ",
            ManagerEmail = "boss@company.test",
            ProbationDays = 119,
            ProbationDueDate = new DateOnly(2027, 5, 30),
        };
        db1.OnboardingPlans.Add(plan);
        db1.SaveChanges();

        var injected = false;
        using var db2 = new OnboardingDbContext(options);
        var racingDb = new RaceInjectingDbContext(db2, () =>
        {
            if (injected) return;
            injected = true;
            db1.ProgressReviews.Add(new ProgressReview
            {
                PlanId = plan.Id,
                Checkpoint = ReviewCheckpoint.Day45,
                Reviewer = ReviewerType.Self,
                Criteria = "[]",
                Focus = "[]",
                SubmittedBy = hire.PersonalEmail,
                SubmittedAt = Now,
            });
            db1.SaveChanges();
        });

        var emp = new FakeCurrentUser(hire.PersonalEmail) { NewHireSessionId = hire.Id };
        var time = new FakeTimeProvider(Now);
        var svc = new ProgressReviewService(
            racingDb, emp, new NewHireIdentity(racingDb, emp), new ScopeAuthorizer(racingDb, emp),
            new AuditTrail(racingDb, emp, time), time);

        ReviewScore[] scores =
        [
            new("งาน", 4, null), new("เรียนรู้", 4, null), new("ทีม", 4, null), new("วินัย", 4, null),
        ];

        await Assert.ThrowsAsync<ConflictException>(() => svc.SubmitSelfAsync(ReviewCheckpoint.Day45, scores));
    }

    // =========================================================================
    // Bug #7: Dashboard ProbationDueSoon & FirstDayInfo TemplateId=null fallback
    // =========================================================================

    [Fact]
    public async Task Dashboard_excludes_plans_with_confirmed_final_probation_from_probation_due_soon()
    {
        using var w = new World(Now); // 2027-05-25 (>= alert date 2027-05-23)

        // ก่อนยืนยันผล: แผนต้องอยู่ใน ProbationDueSoon
        var before = await w.As(World.Hr).Dashboard.GetSummaryAsync();
        Assert.Single(before.ProbationDueSoon, p => p.PlanId == w.Plan.Id);

        // หัวหน้าส่งผล + HR ยืนยัน Pass (แผนยัง Active เพราะยังมีงานบังคับค้าง)
        ProbationCriterion[] four =
            [new("งาน", 4, null), new("ทีม", 4, null), new("วินัย", 5, null), new("เรียนรู้", 4, null)];
        var eval = await w.As(World.Manager).Probation.SubmitAsync(w.Plan.Id, four, ProbationResult.Pass, null, null);
        var confirmed = await w.As(World.Hr).Probation.ConfirmAsync(w.Plan.Id, eval.Id);
        Assert.Equal(PlanStatus.Active, confirmed.PlanStatus);

        // หลังยืนยันผล Pass แล้ว: ต้องไม่อยู่ใน ProbationDueSoon อีก
        var after = await w.As(World.Hr).Dashboard.GetSummaryAsync();
        Assert.Empty(after.ProbationDueSoon);
    }

    [Fact]
    public async Task MyPortalQueries_and_NotificationService_use_global_first_day_info_fallback_when_template_specific_is_absent()
    {
        using var w = new World(World.At(2027, 1, 31)); // D-1 ของ 2027-02-01
        w.Hire.Department = "Engineering";
        w.Hire.WorkLocation = "HQ";
        w.Db.FirstDayInfos.Add(new FirstDayInfo
        {
            TemplateId = null,
            Department = "engineering", // case-insensitive
            WorkLocation = null,
            ArrivalTime = new TimeOnly(9, 0),
            Location = "โถงกลางชั้น 1",
            DressCode = "สุภาพ",
            ContactNote = "ติดต่อ HR",
        });
        await w.Db.SaveChangesAsync();

        var portal = new MyPortalQueries(w.Db, new NewHireIdentity(w.Db, w.User), w.Time);
        var plan = await w.AsNewHire().Db.OnboardingPlans.AsNoTracking().SingleAsync();
        var dto = await portal.GetPlanAsync();
        Assert.NotNull(dto.FirstDayInfo);
        Assert.Equal("โถงกลางชั้น 1", dto.FirstDayInfo!.Location);
        Assert.Equal("09:00", dto.FirstDayInfo.ArrivalTime);

        // มีอีเมลรอบก่อนหน้าแล้ว เพื่อเข้าเงื่อนไข D-1 (FirstDayBodyAsync) ไม่ใช่ late summary
        w.Db.OutboxMessages.Add(new OutboxMessage
        {
            Type = OutboxTypes.Email,
            Payload = "{}",
            DedupeKey = $"nh:{plan.Id}:20270201:14",
        });
        await w.Db.SaveChangesAsync();

        await w.Notifications.QueueDailyAsync(new DateOnly(2027, 1, 31));
        var d1Mail = w.Db.OutboxMessages.Single(m => m.DedupeKey == $"nh:{plan.Id}:20270201:1");
        var payload = JsonSerializer.Deserialize<EmailOutboxPayload>(d1Mail.Payload, JsonSerializerOptions.Web)!;
        Assert.Contains("โถงกลางชั้น 1", payload.HtmlBody);
    }
}
