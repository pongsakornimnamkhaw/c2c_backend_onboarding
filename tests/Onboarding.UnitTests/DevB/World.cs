using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auditing;
using Onboarding.Application.Auth;
using Onboarding.Application.Common;
using Onboarding.Application.Dashboard;
using Onboarding.Application.Documents;
using Onboarding.Application.Notifications;
using Onboarding.Application.Outbox;
using Onboarding.Application.Probation;
using Onboarding.Application.Security;
using Onboarding.Application.Tasks;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;
using Onboarding.Infrastructure.Persistence;
using Onboarding.Infrastructure.Security;

namespace Onboarding.UnitTests.DevB;

internal sealed class FakeEmail : IEmailSender
{
    public List<(string To, string Subject, string Body)> Sent { get; } = [];
    public Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default)
    {
        Sent.Add((to, subject, htmlBody));
        return Task.CompletedTask;
    }
}

internal sealed class FakeStorage : IDocumentStorage
{
    public Dictionary<string, byte[]> Files { get; } = [];
    public async Task SaveAsync(string storageKey, Stream content, string mime, CancellationToken ct = default)
    {
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, ct);
        Files[storageKey] = copy.ToArray();
    }
    public Task<Uri> CreateDownloadUrlAsync(string storageKey, TimeSpan lifetime, CancellationToken ct = default)
        => Task.FromResult(new Uri($"https://storage.test/{storageKey}?minutes={lifetime.TotalMinutes}"));
}

internal sealed class FakeManpower : IManpowerClient
{
    public bool IsEnabled { get; set; }
    public Task<ManpowerSendResult> SendProbationResultAsync(ProbationResultMessage message, CancellationToken ct = default)
        => Task.FromResult(new ManpowerSendResult(ManpowerSendStatus.Sent));
}

/// <summary>โลกจำลองของเทสต์ Dev B: น้องใหม่ 1 คน แผน active ขอบเขต HQ ทีม IT/HR หัวหน้า และ HR</summary>
internal sealed class World : IDisposable
{
    public static readonly DateOnly Start = new(2027, 2, 1);
    public const string HireEmail = "palm@personal.test";
    public const string It = "it@company.test";
    public const string Hr = "hr@company.test";
    public const string Manager = "boss@company.test";

    private readonly TestDbScope _scope = new();
    public OnboardingDbContext Db => _scope.Db;
    public FakeTimeProvider Time { get; }
    public FakeCurrentUser User { get; } = new(null);
    public FakeEmail Email { get; } = new();
    public FakeStorage Storage { get; } = new();
    public FakeManpower Manpower { get; } = new();
    public NewHire Hire { get; }
    public OnboardingPlan Plan { get; }
    public Team ItTeam { get; } = new() { Code = "IT", Name = "ฝ่ายไอที" };
    public Team HrTeam { get; } = new() { Code = "HR", Name = "ฝ่ายบุคคล" };

    public static DateTimeOffset At(int y, int m, int d, int hour = 8)
        => new DateTimeOffset(y, m, d, hour, 0, 0, TimeSpan.FromHours(7)).ToUniversalTime();

    public World(DateTimeOffset? now = null)
    {
        Time = new(now ?? At(2027, 2, 1, 9));
        Db.Teams.AddRange(ItTeam, HrTeam);
        Db.SaveChanges();
        Db.TeamMembers.AddRange(
            new TeamMember { TeamId = ItTeam.Id, EmployeeEmail = It },
            new TeamMember { TeamId = HrTeam.Id, EmployeeEmail = Hr });
        Db.UserRoles.Add(new UserRole { EmployeeEmail = Hr, Role = Roles.Hr, ScopeId = "HQ" });
        Hire = new NewHire
        {
            ManpowerEmployeeId = "EMP-1",
            FirstNameTh = "ปาล์ม",
            LastNameTh = "ใจดี",
            PersonalEmail = HireEmail,
            EmploymentType = EmploymentType.Permanent,
            StartDate = Start,
        };
        Plan = new OnboardingPlan
        {
            NewHire = Hire,
            Status = PlanStatus.Active,
            ScopeId = "HQ",
            ManagerEmail = Manager,
            ProbationDays = 119,
            ProbationDueDate = new DateOnly(2027, 5, 30),
        };
        Plan.Tasks.Add(NewTask("DOC_ID_CARD", AssigneeType.NewHire, -14, upload: "id_card"));
        Plan.Tasks.Add(NewTask("ACCOUNT_SSO", AssigneeType.Team, -5, ItTeam, blocking: true));
        Plan.Tasks.Add(NewTask("IT_NOTEBOOK", AssigneeType.Team, -5, ItTeam, handover: true, blocking: true));
        Plan.Tasks.Add(NewTask("PROBATION_DUE", AssigneeType.Team, 118, HrTeam, stage: OnboardingStage.Probation));
        Db.OnboardingPlans.Add(Plan);
        Db.SaveChanges();
    }

    private static PlanTask NewTask(string code, AssigneeType who, int offset, Team? team = null, bool handover = false,
        bool blocking = false, string? upload = null, OnboardingStage stage = OnboardingStage.PreBoarding) => new()
    {
        TaskCode = code,
        Title = code,
        Stage = stage,
        AssigneeType = who,
        AssigneeTeamId = team?.Id,
        OffsetDays = offset,
        DueDate = Start.AddDays(offset),
        IsMandatory = true,
        IsBlocking = blocking,
        RequiresHandover = handover,
        RequiresUpload = upload is not null,
        DocumentType = upload,
    };

    public PlanTask Task(string code) => Plan.Tasks.Single(t => t.TaskCode == code);

    public World As(string? email)
    {
        User.Email = email;
        User.NewHireSessionId = null;
        return this;
    }

    /// <summary>session จาก magic link ของน้องใหม่คนนี้</summary>
    public World AsNewHire()
    {
        User.Email = HireEmail;
        User.NewHireSessionId = Hire.Id;
        return this;
    }

    private AuditTrail Audit => new(Db, User, Time);
    private ScopeAuthorizer Auth => new(Db, User);
    private NewHireIdentity Identity => new(Db, User);
    private OutboxService Outbox => new(Db, Time);
    private static IOptions<AppOptions> App => Options.Create(new AppOptions());

    public MagicLinkService MagicLinks => new(Db, new TokenHasher(), Email, Time, Options.Create(new AuthOptions()), App,
        Identity, NullLogger<MagicLinkService>.Instance);
    public SsoAccountLinker Sso => new(Db);
    public NotificationService Notifications => new(Db, Outbox, new TokenHasher(), App, Time);
    public TaskAccess Access => new(Db, User, Identity);
    public HandoverService Handovers => new(Db, User, Identity, Auth, Access, Audit, Notifications, Time);
    public TaskQueries Tasks => new(Db, User, Identity, Time);
    public DocumentReviewService Documents => new(Db, User, Identity, Auth, Audit, Storage, Time);
    public ProbationService Probation => new(Db, User, Auth, Audit, Outbox, Manpower, Time);
    public ProgressReviewService Reviews => new(Db, User, Identity, Auth, Audit, Time);
    public DashboardQueries Dashboard => new(Db, Auth, Audit, new(() => new FakeNationalIdEncryptor()), Time);

    public void Dispose() => _scope.Dispose();
}
