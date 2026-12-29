using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Common;
using Onboarding.Application.Dashboard;
using Onboarding.Application.Outbox;
using Onboarding.Application.Plans;
using Onboarding.Application.Security;
using Onboarding.Application.Tasks;
using Onboarding.Application.Templates;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Notifications;

/// <summary>
/// สร้างอีเมลลง outbox (พร้อม dedupe key) — ไม่ส่งตรง
/// น้องใหม่ D-14/D-7/D-3/D-1 · สรุปงานรายวัน 1 อีเมลต่อคน · งานขวางวันแรก 7/3/1 วัน · เตือนประเมินทดลองงาน (สเปกข้อ 13)
/// งานติดหรือเกินกำหนดถึง HR และหัวหน้า · เตือนก่อนรอบประเมิน 7 วัน
/// </summary>
public sealed class NotificationService(
    IOnboardingDbContext db,
    OutboxService outbox,
    ITokenHasher hasher,
    IOptions<AppOptions> appOptions,
    TimeProvider time)
{
    private static readonly int[] NewHireMilestones = [14, 7, 3, 1];
    private static readonly int[] ReadinessMilestones = [7, 3, 1];
    public const int DigestWindowDays = 3;

    /// <summary>น้องใหม่แจ้งปัญหา → ทีมเจ้าของงานและ HR ในขอบเขต · ผู้เรียกเป็นคน SaveChanges</summary>
    public async Task QueueIssueAlertAsync(PlanTask task, string reason, CancellationToken ct = default)
    {
        var recipients = (await OwnersAsync(task, task.Plan, ct)).Union(await HrAsync(task.Plan.ScopeId, ct), StringComparer.OrdinalIgnoreCase);
        var body = $"<p>{Encode(FullName(task.Plan.NewHire))} แจ้งปัญหางาน \"{Encode(task.Title)}\"</p><p>{Encode(reason)}</p>";
        foreach (var to in recipients)
            await outbox.EnqueueAsync(OutboxTypes.Email, Payload(to, "แจ้งปัญหาการรับของ", body), ct: ct);
    }

    /// <summary>งานประจำวันของ scheduler — รันซ้ำวันเดิมได้ ไม่ส่งซ้ำ</summary>
    /// <returns>จำนวนอีเมลที่เพิ่มเข้า outbox</returns>
    public async Task<int> QueueDailyAsync(DateOnly today, CancellationToken ct = default)
    {
        var plans = await db.OnboardingPlans
            .Include(p => p.NewHire)
            .Include(p => p.Tasks).ThenInclude(t => t.AssigneeTeam)
            .Include(p => p.Tasks).ThenInclude(t => t.BlockedWaitingTeam)
            .Include(p => p.Evaluations)
            .Include(p => p.Reviews)
            .Where(p => p.Status == PlanStatus.Active)
            .ToListAsync(ct);

        var queued = 0;
        foreach (var plan in plans)
        {
            queued += await QueueNewHireAsync(plan, today, ct);
            queued += await QueueReadinessAsync(plan, today, ct);
            queued += await QueueProbationAsync(plan, today, ct);
            queued += await QueueReviewReminderAsync(plan, today, ct);
        }
        queued += await QueueDigestAsync(plans, today, ct);
        queued += await QueueFollowUpAsync(plans, today, ct);
        return queued;
    }

    private async Task<int> QueueNewHireAsync(OnboardingPlan plan, DateOnly today, CancellationToken ct)
    {
        var hire = plan.NewHire;
        var to = hire.PersonalEmail ?? hire.CompanyEmail;
        var daysLeft = hire.StartDate.DayNumber - today.DayNumber;
        if (to is null || daysLeft < 1 || daysLeft > NewHireMilestones[0]) return 0;

        var milestone = NewHireMilestones.Where(m => m >= daysLeft).Min();
        var prefix = $"nh:{plan.Id}:{KeyDate(hire.StartDate)}:";
        var key = prefix + milestone;

        // รับข้อมูลช้ากว่าวันเตือน: ยังไม่เคยส่งอะไรเลยและเลยวัน D-14 มาแล้ว → สรุปครั้งเดียว
        var late = daysLeft < NewHireMilestones[0]
            && !await db.OutboxMessages.AnyAsync(m => m.DedupeKey != null && m.DedupeKey.StartsWith(prefix), ct);

        var openTasks = plan.Tasks.Where(t => t.AssigneeType == AssigneeType.NewHire && TaskQueries.IsOpen(t.Status)).ToList();
        var (subject, body) = late
            ? ("สรุปสิ่งที่ต้องทำก่อนเริ่มงาน", $"<p>ยินดีต้อนรับ เริ่มงานวันที่ {Iso(hire.StartDate)}</p>{TaskList(openTasks)}")
            : milestone switch
            {
                14 => ("ยินดีต้อนรับสู่ทีม", $"<p>เริ่มงานวันที่ {Iso(hire.StartDate)}</p>"),
                7 => ("สิ่งที่ต้องเตรียมก่อนเริ่มงาน", TaskList(openTasks)),
                3 => ("เอกสารที่ยังขาด", TaskList([.. openTasks.Where(t => t.RequiresUpload)])),
                _ => ("ข้อมูลวันแรก", await FirstDayBodyAsync(plan, ct)),
            };
        body += $"<p><a href=\"{appOptions.Value.FrontendBaseUrl.TrimEnd('/')}/welcome\">ขอลิงก์เข้าสู่ระบบ</a></p>";

        var queued = await QueueAsync(to, subject, body, key, ct);

        var critical = plan.Tasks.Where(t => (t.IsMandatory || t.IsBlocking) && TaskQueries.IsOpen(t.Status) && t.DueDate <= today).ToList();
        if (late && queued == 1 && critical.Count > 0)
        {
            foreach (var hr in await HrAsync(plan.ScopeId, ct))
                queued += await QueueAsync(hr, "รับข้อมูลช้า: มีงานสำคัญค้าง",
                    $"<p>{Encode(FullName(hire))}</p>{TaskList(critical)}", $"nh-late-hr:{plan.Id}:{Who(hr)}", ct);
        }
        return queued;
    }

    private async Task<int> QueueReadinessAsync(OnboardingPlan plan, DateOnly today, CancellationToken ct)
    {
        var start = plan.NewHire.StartDate;
        var daysLeft = start.DayNumber - today.DayNumber;
        if (daysLeft < 1 || daysLeft > ReadinessMilestones[0]) return 0;

        var milestone = ReadinessMilestones.Where(m => m >= daysLeft).Min();
        var unready = plan.Tasks.Where(t => t.IsBlocking && !DashboardQueries.IsReady(t)).ToList();
        if (unready.Count == 0) return 0;

        var perRecipient = new Dictionary<string, List<PlanTask>>(StringComparer.OrdinalIgnoreCase);
        var hr = await HrAsync(plan.ScopeId, ct);
        foreach (var task in unready)
            foreach (var to in (await OwnersAsync(task, plan, ct)).Union(hr, StringComparer.OrdinalIgnoreCase))
                (perRecipient.TryGetValue(to, out var list) ? list : perRecipient[to] = []).Add(task);

        var queued = 0;
        foreach (var (to, tasks) in perRecipient)
        {
            queued += await QueueAsync(to, $"งานก่อนวันเริ่มงานยังไม่พร้อม: {FullName(plan.NewHire)}",
                $"<p>เริ่มงาน {Iso(start)}</p>{TaskList(tasks)}",
                $"ready:{plan.Id}:{KeyDate(start)}:{milestone}:{Who(to)}", ct);
        }
        return queued;
    }

    private async Task<int> QueueProbationAsync(OnboardingPlan plan, DateOnly today, CancellationToken ct)
    {
        if (plan.ProbationDueDate is not { } due) return 0;
        var decided = plan.Evaluations.Any(e => e.HrConfirmedBy != null && e.ManagerResult != ProbationResult.Extend);
        if (decided || today < DueDateCalculator.ProbationAlertDate(plan.NewHire.StartDate, due)) return 0;

        var name = FullName(plan.NewHire);
        var pending = plan.Evaluations.Any(e => e.HrConfirmedBy == null);
        var queued = 0;

        if (!pending && plan.ManagerEmail is not null && today <= due)
        {
            queued += await QueueAsync(plan.ManagerEmail, $"ถึงรอบประเมินทดลองงาน: {name}",
                $"<p>ครบกำหนด {Iso(due)}</p>", $"prob:{plan.Id}:{KeyDate(due)}", ct);
            // งาน "เปิดประเมิน" ของระบบถือว่าทำแล้ว
            foreach (var task in plan.Tasks.Where(t => t.AssigneeType == AssigneeType.System
                         && t.Stage == OnboardingStage.Probation && t.Status == PlanTaskStatus.Todo && !t.RequiresHandover))
            {
                task.Start();
                task.Complete("system", time.GetUtcNow());
            }
            await db.SaveChangesAsync(ct);
        }

        if (today > due)
        {
            foreach (var hr in await HrAsync(plan.ScopeId, ct))
                queued += await QueueAsync(hr, $"ประเมินทดลองงานเลยกำหนด: {name}",
                    $"<p>ครบกำหนด {Iso(due)} และยังไม่มีผลที่ยืนยันแล้ว</p>",
                    $"prob-overdue:{plan.Id}:{KeyDate(due)}:{Who(hr)}", ct);
        }
        return queued;
    }

    private async Task<int> QueueDigestAsync(List<OnboardingPlan> plans, DateOnly today, CancellationToken ct)
    {
        var until = today.AddDays(DigestWindowDays);
        var perRecipient = new Dictionary<string, List<PlanTask>>(StringComparer.OrdinalIgnoreCase);
        foreach (var plan in plans)
            foreach (var task in plan.Tasks.Where(t => TaskQueries.IsOpen(t.Status) && t.Status != PlanTaskStatus.ReadyForPickup && t.DueDate <= until))
                foreach (var to in await OwnersAsync(task, plan, ct))
                    (perRecipient.TryGetValue(to, out var list) ? list : perRecipient[to] = []).Add(task);

        var queued = 0;
        foreach (var (to, tasks) in perRecipient)
        {
            var overdue = tasks.Count(t => t.DueDate < today);
            queued += await QueueAsync(to, $"งานประจำวัน {tasks.Count} รายการ (เลยกำหนด {overdue})",
                TaskList(tasks), $"digest:{KeyDate(today)}:{Who(to)}", ct);
        }
        return queued;
    }

    /// <summary>
    /// เตือนก่อนครบกำหนดรอบประเมิน 7 วัน: หัวหน้า (รอบ 45/90 — รอบสุดท้ายมีเตือนประเมินทดลองงานอยู่แล้ว)
    /// และพนักงานให้ประเมินตัวเอง · ส่งแล้วไม่เตือน
    /// </summary>
    private async Task<int> QueueReviewReminderAsync(OnboardingPlan plan, DateOnly today, CancellationToken ct)
    {
        if (plan.ProbationDueDate is not { } probationDue) return 0;

        var name = FullName(plan.NewHire);
        var hireEmail = plan.NewHire.CompanyEmail ?? plan.NewHire.PersonalEmail;
        var link = $"<p><a href=\"{appOptions.Value.FrontendBaseUrl.TrimEnd('/')}\">เปิดระบบ</a></p>";
        var queued = 0;

        foreach (var checkpoint in Enum.GetValues<ReviewCheckpoint>())
        {
            var due = DueDateCalculator.ReviewDueDate(plan.NewHire.StartDate, probationDue, checkpoint);
            var interim = checkpoint != ReviewCheckpoint.Final;
            if ((interim && due >= probationDue) || today > due || today < due.AddDays(-DueDateCalculator.ReviewReminderLeadDays))
                continue;

            var label = checkpoint switch
            {
                ReviewCheckpoint.Day45 => "รอบวันที่ 45",
                ReviewCheckpoint.Day90 => "รอบวันที่ 90",
                _ => "รอบตัดสินผล",
            };
            bool Sent(ReviewerType by) => plan.Reviews.Any(r => r.Checkpoint == checkpoint && r.Reviewer == by);
            var key = $"review:{plan.Id}:{checkpoint}:{KeyDate(due)}";

            if (interim && !Sent(ReviewerType.Manager) && plan.ManagerEmail is not null)
                queued += await QueueAsync(plan.ManagerEmail, $"ใกล้ถึงรอบประเมิน{label}: {name}",
                    $"<p>ครบกำหนด {Iso(due)}</p>{link}", $"{key}:{Who(plan.ManagerEmail)}", ct);

            if (!Sent(ReviewerType.Self) && hireEmail is not null)
                queued += await QueueAsync(hireEmail, $"ประเมินตัวเอง{label}",
                    $"<p>ครบกำหนด {Iso(due)}</p>{link}", $"{key}:self", ct);
        }
        return queued;
    }

    /// <summary>งานติดหรือเกินกำหนด → HR ในขอบเขตและหัวหน้าของแผน รวมเป็นวันละ 1 อีเมลต่อคน</summary>
    private async Task<int> QueueFollowUpAsync(List<OnboardingPlan> plans, DateOnly today, CancellationToken ct)
    {
        var perRecipient = new Dictionary<string, List<(OnboardingPlan Plan, PlanTask Task)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var plan in plans)
        {
            var stuck = plan.Tasks.Where(t => DashboardQueries.IsBlocked(t) || DashboardQueries.IsOverdue(t, today)).ToList();
            if (stuck.Count == 0) continue;

            IEnumerable<string> recipients = await HrAsync(plan.ScopeId, ct);
            if (plan.ManagerEmail is not null) recipients = recipients.Append(plan.ManagerEmail);

            foreach (var to in recipients.Distinct(StringComparer.OrdinalIgnoreCase))
                (perRecipient.TryGetValue(to, out var list) ? list : perRecipient[to] = [])
                    .AddRange(stuck.Select(t => (plan, t)));
        }

        var queued = 0;
        foreach (var (to, items) in perRecipient)
        {
            var blocked = items.Count(i => DashboardQueries.IsBlocked(i.Task));
            var overdue = items.Count(i => DashboardQueries.IsOverdue(i.Task, today));
            var rows = items
                .OrderByDescending(i => DashboardQueries.IsBlocked(i.Task)).ThenBy(i => i.Task.DueDate)
                .Select(i => $"<li>{Encode(FullName(i.Plan.NewHire))}: {Encode(i.Task.Title)}{Problem(i.Task, today)}</li>");
            queued += await QueueAsync(to, $"งานที่ต้องติดตาม {items.Count} รายการ (ติด {blocked} · เกินกำหนด {overdue})",
                $"<ul>{string.Concat(rows)}</ul>", $"followup:{KeyDate(today)}:{Who(to)}", ct);
        }
        return queued;
    }

    private static string Problem(PlanTask task, DateOnly today)
    {
        var text = "";
        if (DashboardQueries.IsBlocked(task))
        {
            var waiting = task.BlockedWaitingTeam is { } team ? $" · รอ {team.Name}" : "";
            text += $" — ติด: {Encode(task.BlockedReason)}{Encode(waiting)}";
        }
        if (DashboardQueries.IsOverdue(task, today)) text += $" — เกินกำหนด (ครบ {Iso(task.DueDate)})";
        return text;
    }

    private async Task<string> FirstDayBodyAsync(OnboardingPlan plan, CancellationToken ct)
    {
        var infos = await db.FirstDayInfos.AsNoTracking()
            .Where(i => i.TemplateId == null || i.TemplateId == plan.TemplateId)
            .ToListAsync(ct);
        var info = FirstDayInfoService.SelectBest(infos, plan.TemplateId, plan.NewHire.Department, plan.NewHire.WorkLocation);
        return info is null
            ? "<p>พรุ่งนี้วันเริ่มงาน กรุณาติดต่อ HR เพื่อยืนยันเวลาและสถานที่</p>"
            : $"<p>เวลา {info.ArrivalTime?.ToString("HH:mm", CultureInfo.InvariantCulture)} ที่ {Encode(info.Location)}</p><p>การแต่งกาย: {Encode(info.DressCode)}</p><p>{Encode(info.ContactNote)}</p>";
    }

    /// <summary>อีเมลของผู้รับผิดชอบงาน (ตรงกับกติกาใน TaskAccess)</summary>
    private async Task<IReadOnlyList<string>> OwnersAsync(PlanTask task, OnboardingPlan plan, CancellationToken ct)
    {
        string? single = task.AssigneeType switch
        {
            AssigneeType.Manager => plan.ManagerEmail,
            AssigneeType.Buddy => plan.BuddyEmail,
            AssigneeType.NewHire => plan.NewHire.CompanyEmail ?? plan.NewHire.PersonalEmail,
            AssigneeType.Team => task.AssigneeEmail,
            _ => null,
        };
        if (single is not null) return [single];
        if (task.AssigneeType != AssigneeType.Team) return [];

        return await db.TeamMembers.AsNoTracking()
            .Where(m => m.TeamId == task.AssigneeTeamId)
            .Select(m => m.EmployeeEmail)
            .ToListAsync(ct);
    }

    private async Task<IReadOnlyList<string>> HrAsync(string? scopeId, CancellationToken ct)
        => await db.UserRoles.AsNoTracking()
            .Where(r => r.Role == Roles.Hr && (r.ScopeId == ScopeAuthorizer.AllScopes || r.ScopeId == scopeId))
            .Select(r => r.EmployeeEmail)
            .Distinct()
            .ToListAsync(ct);

    private async Task<int> QueueAsync(string to, string subject, string body, string dedupeKey, CancellationToken ct)
    {
        if (!await outbox.EnqueueAsync(OutboxTypes.Email, Payload(to, subject, body), dedupeKey, ct)) return 0;
        try
        {
            await db.SaveChangesAsync(ct);   // ทีละรายการ: รายการถัดไปเห็นคีย์นี้แล้ว
            return 1;
        }
        catch (DbUpdateException)
        {
            // instance อื่นใส่คีย์เดียวกันไปก่อน (unique index) — ทิ้งของเราแล้วทำต่อ
            foreach (var duplicate in db.OutboxMessages.Local.Where(m => m.DedupeKey == dedupeKey).ToList())
                db.OutboxMessages.Remove(duplicate);
            if (!await db.OutboxMessages.AsNoTracking().AnyAsync(m => m.DedupeKey == dedupeKey, ct)) throw;
            return 0;
        }
    }

    /// <summary>ไม่ใส่อีเมลตรง ๆ ใน dedupe key</summary>
    private string Who(string email) => hasher.Hash(email.ToLowerInvariant())[..16];

    private static string Payload(string to, string subject, string body)
        => JsonSerializer.Serialize(new EmailOutboxPayload(to, subject, body), JsonSerializerOptions.Web);

    private static string TaskList(IReadOnlyCollection<PlanTask> tasks) => tasks.Count == 0
        ? "<p>ไม่มีรายการค้าง</p>"
        : "<ul>" + string.Concat(tasks.OrderBy(t => t.DueDate).Select(t => $"<li>{Encode(t.Title)} (ครบ {Iso(t.DueDate)})</li>")) + "</ul>";

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string KeyDate(DateOnly date) => date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static string FullName(NewHire n) => $"{n.FirstNameTh} {n.LastNameTh}";

    private static string Encode(string? text) => WebUtility.HtmlEncode(text ?? "");
}
