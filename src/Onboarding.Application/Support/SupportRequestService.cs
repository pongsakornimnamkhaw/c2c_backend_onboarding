using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auth;
using Onboarding.Application.Common;
using Onboarding.Application.Outbox;
using Onboarding.Application.Security;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Support;

public sealed record CreateSupportRequest(int TeamId, string Topic, string Detail);

public sealed record ResolveSupportRequest(string Note);

public sealed record SupportRequestDto(
    int Id,
    int NewHireId,
    string NewHireName,
    int PlanId,
    int TeamId,
    string TeamCode,
    string TeamName,
    string Topic,
    string Detail,
    SupportRequestStatus Status,
    string? ResolutionNote,
    string? HandledBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? ResolvedAt);

/// <summary>
/// จัดการเรื่องขอความช่วยเหลือที่พนักงานส่งให้ฝ่ายสนับสนุน (A4)
/// กติกา: ฝ่ายอื่นมองไม่เห็นและไม่สามารถจัดการเรื่องที่ไม่ใช่ของฝ่ายตัวเองได้ · ส่งแจ้งเตือนผ่าน OutboxService ในทรานแซกชันเดียวกัน
/// </summary>
public sealed class SupportRequestService(
    IOnboardingDbContext db,
    NewHireIdentity identity,
    ScopeAuthorizer auth,
    OutboxService outbox,
    TimeProvider time)
{
    public async Task<List<SupportRequestDto>> ListMineAsync(CancellationToken ct = default)
    {
        var hireId = await identity.RequireAsync(ct);

        return await db.SupportRequests.AsNoTracking()
            .Where(r => r.NewHireId == hireId)
            .OrderByDescending(r => r.Id)
            .Select(r => new SupportRequestDto(
                r.Id,
                r.NewHireId,
                r.NewHire.FirstNameTh + " " + r.NewHire.LastNameTh,
                r.PlanId,
                r.TeamId,
                r.Team.Code,
                r.Team.Name,
                r.Topic,
                r.Detail,
                r.Status,
                r.ResolutionNote,
                r.HandledBy,
                r.CreatedAt,
                r.StartedAt,
                r.ResolvedAt))
            .ToListAsync(ct);
    }

    public const int MaxTopicLength = 200;
    public const int MaxDetailLength = 2000;
    public const int MaxNoteLength = 2000;

    public async Task<SupportRequestDto> CreateAsync(CreateSupportRequest req, CancellationToken ct = default)
    {
        if (req.TeamId <= 0)
            throw Invalid.Field("teamId", "กรุณาเลือกฝ่ายที่ต้องการขอความช่วยเหลือ");

        var topic = (req.Topic ?? "").Trim();
        var detail = (req.Detail ?? "").Trim();
        if (string.IsNullOrWhiteSpace(topic))
            throw Invalid.Field("topic", "กรุณาระบุหัวข้อเรื่อง");
        if (topic.Length > MaxTopicLength)
            throw Invalid.Field("topic", $"หัวข้อต้องไม่เกิน {MaxTopicLength} ตัวอักษร");
        if (string.IsNullOrWhiteSpace(detail))
            throw Invalid.Field("detail", "กรุณาระบุรายละเอียดของปัญหา");
        if (detail.Length > MaxDetailLength)
            throw Invalid.Field("detail", $"รายละเอียดต้องไม่เกิน {MaxDetailLength} ตัวอักษร");

        var hireId = await identity.RequireAsync(ct);

        var plan = await db.OnboardingPlans.AsNoTracking()
            .Include(p => p.NewHire)
            .Where(p => p.NewHireId == hireId && p.Status != PlanStatus.Cancelled)
            .OrderByDescending(p => p.Id)
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("ไม่พบแผน Onboarding ที่ใช้งานอยู่");

        var team = await db.Teams.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == req.TeamId, ct)
            ?? throw new NotFoundException("ไม่พบฝ่ายที่ระบุ");

        var now = time.GetUtcNow();
        var entity = new SupportRequest
        {
            NewHireId = hireId,
            PlanId = plan.Id,
            TeamId = team.Id,
            Topic = topic,
            Detail = detail,
            Status = SupportRequestStatus.Open,
            CreatedAt = now,
        };

        db.SupportRequests.Add(entity);

        var teamEmails = await db.TeamMembers.AsNoTracking()
            .Where(m => m.TeamId == team.Id)
            .Select(m => m.EmployeeEmail)
            .ToListAsync(ct);

        var body = $"<p>{Encode(plan.NewHire.FirstNameTh)} {Encode(plan.NewHire.LastNameTh)} ขอความช่วยเหลือเรื่อง \"{Encode(entity.Topic)}\"</p>"
            + $"<p>{Encode(entity.Detail)}</p>";
        foreach (var to in teamEmails.Distinct(StringComparer.OrdinalIgnoreCase))
            await outbox.EnqueueAsync(OutboxTypes.Email, Payload(to, "มีเรื่องขอความช่วยเหลือใหม่", body), ct: ct);

        await db.SaveChangesAsync(ct);

        return new SupportRequestDto(
            entity.Id,
            entity.NewHireId,
            $"{plan.NewHire.FirstNameTh} {plan.NewHire.LastNameTh}",
            entity.PlanId,
            team.Id,
            team.Code,
            team.Name,
            entity.Topic,
            entity.Detail,
            entity.Status,
            entity.ResolutionNote,
            entity.HandledBy,
            entity.CreatedAt,
            entity.StartedAt,
            entity.ResolvedAt);
    }

    public async Task<List<SupportRequestDto>> ListForMyTeamsAsync(
        SupportRequestStatus? status = null,
        CancellationToken ct = default)
    {
        var myTeamIds = await RequireMyTeamIdsAsync(ct);

        var query = db.SupportRequests.AsNoTracking()
            .Where(r => myTeamIds.Contains(r.TeamId));

        if (status.HasValue)
            query = query.Where(r => r.Status == status.Value);

        return await query
            .OrderByDescending(r => r.Id)
            .Select(r => new SupportRequestDto(
                r.Id,
                r.NewHireId,
                r.NewHire.FirstNameTh + " " + r.NewHire.LastNameTh,
                r.PlanId,
                r.TeamId,
                r.Team.Code,
                r.Team.Name,
                r.Topic,
                r.Detail,
                r.Status,
                r.ResolutionNote,
                r.HandledBy,
                r.CreatedAt,
                r.StartedAt,
                r.ResolvedAt))
            .ToListAsync(ct);
    }

    public async Task<SupportRequestDto> StartAsync(int id, CancellationToken ct = default)
    {
        var email = auth.RequireAuthenticatedEmail();
        var myTeamIds = await RequireMyTeamIdsAsync(ct);

        var entity = await db.SupportRequests
            .Include(r => r.NewHire)
            .Include(r => r.Team)
            .FirstOrDefaultAsync(r => r.Id == id && myTeamIds.Contains(r.TeamId), ct)
            ?? throw new ForbiddenException("ไม่มีสิทธิ์จัดการเรื่องขอความช่วยเหลือนี้");

        entity.Start(email, time.GetUtcNow());
        await db.SaveChangesAsync(ct);

        return ToDto(entity);
    }

    public async Task<SupportRequestDto> ResolveAsync(int id, ResolveSupportRequest req, CancellationToken ct = default)
    {
        var note = (req.Note ?? "").Trim();
        if (string.IsNullOrWhiteSpace(note))
            throw Invalid.Field("note", "กรุณาระบุคำตอบหรือแนวทางแก้ไขก่อนปิดเรื่อง");
        if (note.Length > MaxNoteLength)
            throw Invalid.Field("note", $"คำตอบต้องไม่เกิน {MaxNoteLength} ตัวอักษร");

        var email = auth.RequireAuthenticatedEmail();
        var myTeamIds = await RequireMyTeamIdsAsync(ct);

        var entity = await db.SupportRequests
            .Include(r => r.NewHire)
            .Include(r => r.Team)
            .FirstOrDefaultAsync(r => r.Id == id && myTeamIds.Contains(r.TeamId), ct)
            ?? throw new ForbiddenException("ไม่มีสิทธิ์จัดการเรื่องขอความช่วยเหลือนี้");

        entity.Resolve(email, note, time.GetUtcNow());

        var employeeEmail = entity.NewHire.CompanyEmail ?? entity.NewHire.PersonalEmail;
        if (!string.IsNullOrWhiteSpace(employeeEmail))
        {
            var body = $"<p>{Encode(entity.Team.Name)}ตอบเรื่อง \"{Encode(entity.Topic)}\" แล้ว</p><p>{Encode(entity.ResolutionNote!)}</p>";
            await outbox.EnqueueAsync(OutboxTypes.Email, Payload(employeeEmail, "เรื่องขอความช่วยเหลือได้รับคำตอบแล้ว", body),
                $"support-resolved:{entity.Id}", ct);
        }

        await db.SaveChangesAsync(ct);

        return ToDto(entity);
    }

    private async Task<List<int>> RequireMyTeamIdsAsync(CancellationToken ct)
    {
        var email = auth.RequireAuthenticatedEmail().ToLowerInvariant();
        var teamIds = await db.TeamMembers.AsNoTracking()
            .Where(m => m.EmployeeEmail.ToLower() == email)
            .Select(m => m.TeamId)
            .Distinct()
            .ToListAsync(ct);

        if (teamIds.Count == 0)
            throw new ForbiddenException("เฉพาะสมาชิกฝ่ายที่รับผิดชอบเท่านั้นที่ดูและจัดการเรื่องขอความช่วยเหลือได้");

        return teamIds;
    }

    private static string Payload(string to, string subject, string body)
        => JsonSerializer.Serialize(new EmailOutboxPayload(to, subject, body), JsonSerializerOptions.Web);

    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    private static SupportRequestDto ToDto(SupportRequest r)
        => new(
            r.Id,
            r.NewHireId,
            $"{r.NewHire.FirstNameTh} {r.NewHire.LastNameTh}",
            r.PlanId,
            r.TeamId,
            r.Team.Code,
            r.Team.Name,
            r.Topic,
            r.Detail,
            r.Status,
            r.ResolutionNote,
            r.HandledBy,
            r.CreatedAt,
            r.StartedAt,
            r.ResolvedAt);
}
