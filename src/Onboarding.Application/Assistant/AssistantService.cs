using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auth;
using Onboarding.Application.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Assistant;

public sealed record AskAssistantRequest(string Question);

public sealed record AskAssistantResponse(
    string Kind,
    string Text,
    string Source,
    int? SuggestedTeamId,
    bool IsSampleData = false);

/// <summary>
/// แชตบอตช่วยเหลือพนักงานแบบจับคำสำคัญ + ดึงข้อมูลจริงจากระบบ (A3)
/// กติกา: ตอบเฉพาะข้อมูลจริงของพนักงานหรือ FAQ ที่ HR เผยแพร่แล้วเท่านั้น — ไม่รู้ต้องบอกตรง ๆ ห้ามเดา
/// </summary>
public sealed class AssistantService(
    IOnboardingDbContext db,
    NewHireIdentity identity,
    IAssistantAiMatcher? aiMatcher = null)
{
    public const int MaxQuestionLength = 500;

    // ตัด "วันลา"/"วันหยุด" ออกเพื่อให้คำถามนโยบายการลาวิ่งเข้าคลัง FAQ ของ HR แทนที่จะไปดึงกฎประกันสุขภาพ
    private static readonly string[] BenefitKeywords = ["สวัสดิการ", "ประกัน", "กองทุน", "สิทธิประโยชน์", "benefit"];
    private static readonly string[] FirstDayKeywords = ["วันแรก", "แต่งกาย", "ชุดทำงาน", "เริ่มงานกี่โมง", "เข้างานกี่โมง", "ต้องมากี่โมง", "ต้องไปกี่โมง", "ถึงกี่โมง", "สถานที่รายงานตัว", "รายงานตัว", "dress"];
    private static readonly string[] TaskKeywords = ["อีเมล", "email", "บัญชี", "โน้ตบุ๊ก", "โน๊ตบุ๊ค", "คอม", "อุปกรณ์", "laptop", "งานค้าง", "สถานะงาน", "บัตรพนักงาน", "face scan", "จอดรถ"];
    // "บัญชี" ในคำถามเรื่องเงินคือบัญชีธนาคาร ไม่ใช่บัญชีผู้ใช้ในระบบ
    private static readonly string[] MoneyKeywords = ["ธนาคาร", "เงิน", "ตังค์", "ตัง", "โอน", "ค่าจ้าง", "เลขบัญชี", "สมุดบัญชี", "ฝ่ายบัญชี", "แผนกบัญชี"];
    // ลืมรหัสผ่านต้องได้วิธีแก้ ไม่ใช่สถานะงานเปิดบัญชี
    private static readonly string[] ForgotKeywords = ["ลืม", "จำ pass", "จำpass", "จำพาส", "จำรหัส", "รีเซ็ต", "reset"];

    public async Task<AskAssistantResponse> AskAsync(string? question, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(question))
            throw Invalid.Field("question", "กรุณาพิมพ์คำถามที่ต้องการสอบถาม");

        var trimmed = question.Trim();
        if (trimmed.Length > MaxQuestionLength)
            throw Invalid.Field("question", $"คำถามต้องไม่เกิน {MaxQuestionLength} ตัวอักษร");

        var hireId = await identity.RequireAsync(ct);
        var normalized = trimmed.ToLowerInvariant();

        var plan = await db.OnboardingPlans.AsNoTracking()
            .Include(p => p.NewHire)
            .Include(p => p.Tasks).ThenInclude(t => t.AssigneeTeam)
            .Include(p => p.Tasks).ThenInclude(t => t.BlockedWaitingTeam)
            .Where(p => p.NewHireId == hireId && p.Status != PlanStatus.Cancelled)
            .OrderByDescending(p => p.Id)
            .FirstOrDefaultAsync(ct);

        var faqs = await db.FaqEntries.AsNoTracking()
            .Where(f => f.IsPublished)
            .OrderBy(f => f.Id)
            .ToListAsync(ct);

        var bestFaq = FindBestFaq(faqs, normalized);

        // 1) คำถามเกี่ยวกับสถานะงาน/บัญชี/อุปกรณ์ -> ดึงงานจริงจากแผน (และรวมขั้นตอนจาก FAQ ถ้ามี)
        var taskText = WithoutBankAccount(normalized);
        var forgotWithoutFaq = bestFaq is null && ContainsAny(normalized, ForgotKeywords);
        if (plan is not null && !forgotWithoutFaq && ContainsAny(taskText, TaskKeywords))
        {
            var matchedTasks = MatchPlanTasks(plan.Tasks, taskText);
            if (matchedTasks.Count > 0)
            {
                var taskLines = matchedTasks.Select(t =>
                    $"- {t.Title} ({StatusLabel(t.Status)}" +
                    (t.AssigneeTeam is not null ? $" · ดูแลโดย{t.AssigneeTeam.Name}" : "") +
                    $", กำหนด {t.DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)})" +
                    (t.BlockedAt is null ? "" : $" · ติดปัญหา: {t.BlockedReason}") +
                    (t.BlockedWaitingTeam is null ? "" : $" · รอ{t.BlockedWaitingTeam.Name}"));

                var body = bestFaq is not null
                    ? $"{bestFaq.Answer}\n\nสถานะงานของคุณในระบบ:\n{string.Join("\n", taskLines)}"
                    : $"สถานะงานที่เกี่ยวข้องในแผนของคุณ:\n{string.Join("\n", taskLines)}";

                var suggestedTeamId = matchedTasks.FirstOrDefault(t => t.AssigneeTeamId is not null)?.AssigneeTeamId
                    ?? bestFaq?.TeamId;

                return new AskAssistantResponse(
                    "answer",
                    body,
                    bestFaq is not null ? "faq+my_plan" : "my_plan",
                    suggestedTeamId,
                    bestFaq?.IsSampleData ?? false);
            }
        }

        // 2) คำถามเกี่ยวกับสวัสดิการ -> ดึงกฎสวัสดิการจริงตามประเภทการจ้าง
        if (plan is not null && ContainsAny(normalized, BenefitKeywords))
        {
            var rules = await db.BenefitRules.AsNoTracking()
                .Where(b => b.EmploymentType == plan.NewHire.EmploymentType)
                .OrderBy(b => b.EligibleAfterDays)
                .ThenBy(b => b.Name)
                .ToListAsync(ct);

            if (rules.Count > 0)
            {
                var lines = rules.Select(r =>
                {
                    var eligibleDate = plan.NewHire.StartDate.AddDays(r.EligibleAfterDays)
                        .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    var desc = string.IsNullOrWhiteSpace(r.Description) ? "" : $" ({r.Description})";
                    return $"- {r.Name}: เริ่มใช้สิทธิ์วันที่ {eligibleDate}{desc}";
                });
                var hrTeamId = await FindTeamIdByCodeAsync("HR", ct);
                return new AskAssistantResponse(
                    "answer",
                    $"สิทธิ์สวัสดิการตามประเภทการจ้างของคุณ:\n{string.Join("\n", lines)}",
                    "benefits",
                    hrTeamId);
            }
        }

        // 3) คำถามเกี่ยวกับวันแรก/การแต่งกาย/สถานที่ -> ดึงจาก FirstDayInfo
        if (plan is not null && ContainsAny(normalized, FirstDayKeywords))
        {
            var infos = await db.FirstDayInfos.AsNoTracking()
                .Where(i => i.TemplateId == plan.TemplateId)
                .ToListAsync(ct);

            var info = infos
                .Where(i => (i.Department is null || i.Department == plan.NewHire.Department)
                    && (i.WorkLocation is null || i.WorkLocation == plan.NewHire.WorkLocation))
                .OrderByDescending(i => (i.Department is null ? 0 : 2) + (i.WorkLocation is null ? 0 : 1))
                .FirstOrDefault();

            if (info is not null)
            {
                var parts = new List<string>();
                if (info.ArrivalTime is { } at) parts.Add($"เวลารายงานตัว: {at.ToString("HH:mm", CultureInfo.InvariantCulture)} น.");
                if (!string.IsNullOrWhiteSpace(info.Location)) parts.Add($"สถานที่: {info.Location}");
                if (!string.IsNullOrWhiteSpace(info.DressCode)) parts.Add($"การแต่งกาย: {info.DressCode}");
                if (!string.IsNullOrWhiteSpace(info.ContactNote)) parts.Add($"ข้อมูลติดต่อ: {info.ContactNote}");

                if (parts.Count > 0)
                {
                    var hrTeamId = await FindTeamIdByCodeAsync("HR", ct);
                    return new AskAssistantResponse("answer", string.Join("\n", parts), "first_day_info", hrTeamId);
                }
            }
        }

        // 4) คำตอบจากคลัง FAQ ที่ HR เผยแพร่แล้ว (จับคำสำคัญ A3 ก่อน; ถ้าไม่เจอค่อยให้ AI ช่วยเลือก A6)
        if (bestFaq is not null)
        {
            return new AskAssistantResponse(
                "answer",
                bestFaq.Answer,
                "faq",
                bestFaq.TeamId,
                bestFaq.IsSampleData);
        }

        // คำถามที่มีชื่อหรือรหัสของผู้ถามเอง ห้ามส่งออกไปหา AI
        if (aiMatcher is not null && faqs.Count > 0 && !await MentionsAskerAsync(hireId, trimmed, ct))
        {
            var candidates = faqs.Select(f => new FaqCandidate(f.Id, f.Question, f.Keywords)).ToList();
            var aiPickedId = await aiMatcher.PickFaqIdAsync(trimmed, candidates, ct);
            var aiFaq = aiPickedId is { } id ? faqs.FirstOrDefault(f => f.Id == id) : null;
            if (aiFaq is not null)
            {
                return new AskAssistantResponse(
                    "answer",
                    aiFaq.Answer,
                    "faq_ai",
                    aiFaq.TeamId,
                    aiFaq.IsSampleData);
            }
        }

        // 5) ไม่พบคำตอบที่ยืนยันแล้ว -> ตอบว่าไม่รู้ ห้ามเดา
        var hintedTeamId = await GuessTeamIdAsync(normalized, ct);
        return new AskAssistantResponse(
            "unknown",
            "ขออภัย ยังไม่พบคำตอบที่ยืนยันแล้วสำหรับคำถามนี้ คุณสามารถส่งเรื่องให้ฝ่ายที่เกี่ยวข้องช่วยตรวจสอบได้",
            "none",
            hintedTeamId);
    }

    private async Task<bool> MentionsAskerAsync(int hireId, string question, CancellationToken ct)
    {
        var me = await db.NewHires.AsNoTracking()
            .Where(h => h.Id == hireId)
            .Select(h => new { h.FirstNameTh, h.LastNameTh, h.FirstNameEn, h.LastNameEn, h.ManpowerEmployeeId })
            .FirstAsync(ct);

        // ยอมข้าม AI เกินดีกว่าส่งชื่อออกไป เช่นชื่อไทยสั้น ๆ ที่ไปตรงกับส่วนหนึ่งของคำอื่น
        return new[] { me.FirstNameTh, me.LastNameTh, me.FirstNameEn, me.LastNameEn, me.ManpowerEmployeeId }
            .Any(name => !string.IsNullOrWhiteSpace(name) && ContainsName(question, name));
    }

    /// <summary>เทียบโดยยอมให้มีช่องว่างแทรก · ภาษาอังกฤษต้องตรงทั้งคำ ส่วนภาษาไทยไม่เว้นวรรคจึงตรงส่วนหนึ่งก็นับ</summary>
    private static bool ContainsName(string question, string name)
    {
        var letters = name.Where(c => !char.IsWhiteSpace(c)).ToArray();
        var pattern = string.Join(@"\s*", letters.Select(c => Regex.Escape(c.ToString())));
        if (char.IsAsciiLetterOrDigit(letters[0])) pattern = "(?<![A-Za-z0-9])" + pattern;
        if (char.IsAsciiLetterOrDigit(letters[^1])) pattern += "(?![A-Za-z0-9])";
        return Regex.IsMatch(question, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static FaqEntry? FindBestFaq(IReadOnlyList<FaqEntry> faqs, string normalizedQuestion)
    {
        FaqEntry? best = null;
        var bestScore = 0;

        foreach (var faq in faqs)
        {
            var score = 0;
            var keywords = faq.Keywords
                .Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            foreach (var kw in keywords)
            {
                var lower = kw.ToLowerInvariant();
                if (lower.Length >= 2 && normalizedQuestion.Contains(lower, StringComparison.Ordinal))
                    score += 2;
            }

            var faqQ = faq.Question.Trim().ToLowerInvariant();
            if (faqQ.Length >= 4 && (normalizedQuestion.Contains(faqQ, StringComparison.Ordinal) || faqQ.Contains(normalizedQuestion, StringComparison.Ordinal)))
                score += 3;

            if (score > bestScore)
            {
                bestScore = score;
                best = faq;
            }
        }

        return bestScore > 0 ? best : null;
    }

    private static List<PlanTask> MatchPlanTasks(IReadOnlyList<PlanTask> tasks, string normalizedQuestion)
    {
        if (normalizedQuestion.Contains("งานค้าง", StringComparison.Ordinal) || normalizedQuestion.Contains("สถานะงาน", StringComparison.Ordinal))
        {
            return tasks
                .Where(t => t.Status is not (PlanTaskStatus.Done or PlanTaskStatus.Received or PlanTaskStatus.Skipped))
                .OrderBy(t => t.DueDate)
                .Take(5)
                .ToList();
        }

        var matched = new List<PlanTask>();
        foreach (var task in tasks)
        {
            // งาน "อัปโหลดสมุดบัญชี" เป็นเรื่องบัญชีธนาคาร ต้องไม่ติดมากับคำถามเรื่องอีเมลหรือบัญชีผู้ใช้
            var titleLower = WithoutBankAccount(task.Title.ToLowerInvariant());
            var codeLower = task.TaskCode.ToLowerInvariant();
            var hit = TaskKeywords.Any(kw =>
                normalizedQuestion.Contains(kw, StringComparison.Ordinal)
                && (titleLower.Contains(kw, StringComparison.Ordinal)
                    || (kw is "อีเมล" or "email" or "บัญชี" && (titleLower.Contains("อีเมล") || titleLower.Contains("บัญชี") || codeLower.Contains("email") || codeLower.Contains("account")))
                    || (kw is "โน้ตบุ๊ก" or "โน๊ตบุ๊ค" or "คอม" or "อุปกรณ์" or "laptop" && (titleLower.Contains("โน้ตบุ๊ก") || titleLower.Contains("อุปกรณ์") || codeLower.Contains("laptop")))));

            if (hit) matched.Add(task);
        }

        return matched.OrderBy(t => t.DueDate).Take(5).ToList();
    }

    private async Task<int?> FindTeamIdByCodeAsync(string code, CancellationToken ct)
        => await db.Teams.AsNoTracking()
            .Where(t => t.Code == code)
            .Select(t => (int?)t.Id)
            .FirstOrDefaultAsync(ct);

    private async Task<int?> GuessTeamIdAsync(string q, CancellationToken ct)
    {
        // "it" ต้องเป็นคำเดี่ยว ไม่ใช่ตัวอักษรในคำอย่าง visit
        if (ContainsAny(q, ["อีเมล", "email", "คอม", "โน้ตบุ๊ก", "รหัสผ่าน", "wifi", "vpn", "ไอที"])
            || Regex.IsMatch(q, "(?<![a-z])it(?![a-z])"))
            return await FindTeamIdByCodeAsync("IT", ct);
        if (ContainsAny(q, ["เงินเดือน", "ภาษี", "บัญชีธนาคาร", "payroll"]))
            return await FindTeamIdByCodeAsync("PAYROLL", ct);
        if (ContainsAny(q, ["โต๊ะ", "จอดรถ", "บัตร", "face scan", "ธุรการ", "อาคาร"]))
            return await FindTeamIdByCodeAsync("ADMIN", ct);
        if (ContainsAny(q, ["อบรม", "ปฐมนิเทศ", "training"]))
            return await FindTeamIdByCodeAsync("TRAINING", ct);
        if (ContainsAny(q, ["ความปลอดภัย", "safety", "หมวก", "รองเท้าเซฟตี้"]))
            return await FindTeamIdByCodeAsync("SAFETY", ct);
        return await FindTeamIdByCodeAsync("HR", ct);
    }

    /// <summary>ตัดคำว่า "บัญชี" ออกเมื่อข้อความพูดถึงบัญชีธนาคาร</summary>
    private static string WithoutBankAccount(string text)
        => ContainsAny(text, MoneyKeywords) ? text.Replace("บัญชี", "", StringComparison.Ordinal) : text;

    private static bool ContainsAny(string text, IReadOnlyList<string> terms)
        => terms.Any(t => text.Contains(t, StringComparison.Ordinal));

    private static string StatusLabel(PlanTaskStatus status) => status switch
    {
        PlanTaskStatus.Todo => "รอดำเนินการ",
        PlanTaskStatus.InProgress => "กำลังดำเนินการ",
        PlanTaskStatus.ReadyForPickup => "พร้อมรับของ",
        PlanTaskStatus.Received => "รับของแล้ว",
        PlanTaskStatus.IssueReported => "แจ้งปัญหาไว้",
        PlanTaskStatus.Done => "เสร็จสิ้น",
        PlanTaskStatus.Skipped => "ข้ามแล้ว",
        _ => status.ToString(),
    };
}
