using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Common;
using Onboarding.Application.Security;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;

namespace Onboarding.Application.Assistant;

public sealed record FaqRequest(
    string Question,
    string Answer,
    string? Keywords,
    int? TeamId,
    bool IsPublished = true,
    bool IsSampleData = false);

public sealed record FaqDto(
    int Id,
    string Question,
    string Answer,
    string Keywords,
    int? TeamId,
    string? TeamCode,
    string? TeamName,
    bool IsPublished,
    bool IsSampleData,
    string? UpdatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>จัดการคลังคำตอบ FAQ สำหรับแชตบอต — เฉพาะ HR หรือผู้ดูแลแม่แบบเท่านั้น</summary>
public sealed class FaqService(IOnboardingDbContext db, ScopeAuthorizer auth, ICurrentUser currentUser, TimeProvider time)
{
    public async Task<List<FaqDto>> ListAsync(CancellationToken ct = default)
    {
        await auth.RequireHrOrTemplateAdminAsync(ct);

        return await db.FaqEntries.AsNoTracking()
            .OrderBy(f => f.Id)
            .Select(f => new FaqDto(
                f.Id,
                f.Question,
                f.Answer,
                f.Keywords,
                f.TeamId,
                f.Team != null ? f.Team.Code : null,
                f.Team != null ? f.Team.Name : null,
                f.IsPublished,
                f.IsSampleData,
                f.UpdatedBy,
                f.CreatedAt,
                f.UpdatedAt))
            .ToListAsync(ct);
    }

    public async Task<FaqDto> CreateAsync(FaqRequest req, CancellationToken ct = default)
    {
        await auth.RequireHrOrTemplateAdminAsync(ct);
        Validate(req);

        Team? team = null;
        if (req.TeamId is { } teamId)
        {
            team = await db.Teams.AsNoTracking().FirstOrDefaultAsync(t => t.Id == teamId, ct)
                ?? throw new NotFoundException("ไม่พบฝ่ายที่ระบุ");
        }

        var now = time.GetUtcNow();
        var entry = new FaqEntry
        {
            Question = req.Question.Trim(),
            Answer = req.Answer.Trim(),
            Keywords = (req.Keywords ?? "").Trim(),
            TeamId = req.TeamId,
            IsPublished = req.IsPublished,
            IsSampleData = req.IsSampleData,
            UpdatedBy = currentUser.ActorEmail,
            CreatedAt = now,
            UpdatedAt = now,
        };

        db.FaqEntries.Add(entry);
        await db.SaveChangesAsync(ct);

        return ToDto(entry, team);
    }

    public async Task<FaqDto> UpdateAsync(int id, FaqRequest req, CancellationToken ct = default)
    {
        await auth.RequireHrOrTemplateAdminAsync(ct);
        Validate(req);

        var entry = await db.FaqEntries.FirstOrDefaultAsync(f => f.Id == id, ct)
            ?? throw new NotFoundException("ไม่พบรายการคำถามที่ต้องการแก้ไข");

        Team? team = null;
        if (req.TeamId is { } teamId)
        {
            team = await db.Teams.AsNoTracking().FirstOrDefaultAsync(t => t.Id == teamId, ct)
                ?? throw new NotFoundException("ไม่พบฝ่ายที่ระบุ");
        }

        entry.Question = req.Question.Trim();
        entry.Answer = req.Answer.Trim();
        entry.Keywords = (req.Keywords ?? "").Trim();
        entry.TeamId = req.TeamId;
        entry.IsPublished = req.IsPublished;
        entry.IsSampleData = req.IsSampleData;
        entry.UpdatedBy = currentUser.ActorEmail;
        entry.UpdatedAt = time.GetUtcNow();

        await db.SaveChangesAsync(ct);

        return ToDto(entry, team);
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        await auth.RequireHrOrTemplateAdminAsync(ct);

        var entry = await db.FaqEntries.FirstOrDefaultAsync(f => f.Id == id, ct)
            ?? throw new NotFoundException("ไม่พบรายการคำถามที่ต้องการลบ");

        db.FaqEntries.Remove(entry);
        await db.SaveChangesAsync(ct);
    }

    public const int MaxQuestionLength = 500;
    public const int MaxAnswerLength = 4000;
    public const int MaxKeywordsLength = 500;

    private static void Validate(FaqRequest req)
    {
        var q = req.Question?.Trim();
        var a = req.Answer?.Trim();
        var kw = (req.Keywords ?? "").Trim();

        if (string.IsNullOrWhiteSpace(q))
            throw Invalid.Field("question", "กรุณาระบุคำถาม");
        if (q.Length > MaxQuestionLength)
            throw Invalid.Field("question", $"คำถามต้องไม่เกิน {MaxQuestionLength} ตัวอักษร");
        if (string.IsNullOrWhiteSpace(a))
            throw Invalid.Field("answer", "กรุณาระบุคำตอบ");
        if (a.Length > MaxAnswerLength)
            throw Invalid.Field("answer", $"คำตอบต้องไม่เกิน {MaxAnswerLength} ตัวอักษร");
        if (kw.Length > MaxKeywordsLength)
            throw Invalid.Field("keywords", $"คำสำคัญต้องไม่เกิน {MaxKeywordsLength} ตัวอักษร");
    }

    private static FaqDto ToDto(FaqEntry e, Team? team)
        => new(
            e.Id,
            e.Question,
            e.Answer,
            e.Keywords,
            e.TeamId,
            team?.Code,
            team?.Name,
            e.IsPublished,
            e.IsSampleData,
            e.UpdatedBy,
            e.CreatedAt,
            e.UpdatedAt);
}
