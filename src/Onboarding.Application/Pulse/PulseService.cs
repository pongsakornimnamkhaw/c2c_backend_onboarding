using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auth;
using Onboarding.Application.Common;
using Onboarding.Application.Security;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Pulse;

public sealed record SubmitPulseRequest(
    PulseMoment? Moment,
    int Mood,
    string? Comment,
    bool WantsContact);

public sealed record MyPulseDto(
    int Id,
    PulseMoment Moment,
    int Mood,
    string? Comment,
    bool WantsContact,
    DateTimeOffset SubmittedAt);

public sealed record HrPulseDto(
    int Id,
    int PlanId,
    int NewHireId,
    string NewHireName,
    string? Department,
    string? ScopeId,
    PulseMoment Moment,
    int Mood,
    string? Comment,
    bool WantsContact,
    DateTimeOffset SubmittedAt);

/// <summary>
/// เก็บความรู้สึกของพนักงานใหม่ระหว่าง Onboarding (A5)
/// กติกา: ไม่คิดคะแนนผ่านโปร · หัวหน้าและฝ่ายอื่นห้ามดู (403) · เฉพาะ HR ในขอบเขตเท่านั้นที่ดูได้ · ไม่ลง audit_logs
/// </summary>
public sealed class PulseService(
    IOnboardingDbContext db,
    NewHireIdentity identity,
    ScopeAuthorizer auth,
    TimeProvider time)
{
    public async Task<List<MyPulseDto>> ListMineAsync(CancellationToken ct = default)
    {
        var hireId = await identity.RequireAsync(ct);

        var planId = await db.OnboardingPlans.AsNoTracking()
            .Where(p => p.NewHireId == hireId && p.Status != PlanStatus.Cancelled)
            .OrderByDescending(p => p.Id)
            .Select(p => (int?)p.Id)
            .FirstOrDefaultAsync(ct);

        if (planId is null) return [];

        return await db.PulseResponses.AsNoTracking()
            .Where(r => r.PlanId == planId.Value)
            .OrderBy(r => r.Id)
            .Select(r => new MyPulseDto(
                r.Id,
                r.Moment,
                r.Mood,
                r.Comment,
                r.WantsContact,
                r.SubmittedAt))
            .ToListAsync(ct);
    }

    public const int MaxCommentLength = 1000;

    public async Task<MyPulseDto> SubmitAsync(SubmitPulseRequest req, CancellationToken ct = default)
    {
        var moment = req.Moment ?? throw Invalid.Field("moment", "กรุณาระบุช่วงเวลาที่ตอบแบบสอบถาม");
        if (!Enum.IsDefined(moment))
            throw Invalid.Field("moment", "ช่วงเวลาที่ตอบแบบสอบถามไม่ถูกต้อง");
        if (req.Mood is < 1 or > 5)
            throw Invalid.Field("mood", "คะแนนความรู้สึกต้องอยู่ระหว่าง 1 ถึง 5");

        var comment = string.IsNullOrWhiteSpace(req.Comment) ? null : req.Comment.Trim();
        if (comment is { Length: > MaxCommentLength })
            throw Invalid.Field("comment", $"ความเห็นต้องไม่เกิน {MaxCommentLength} ตัวอักษร");

        var hireId = await identity.RequireAsync(ct);
        var planId = await db.OnboardingPlans.AsNoTracking()
            .Where(p => p.NewHireId == hireId && p.Status != PlanStatus.Cancelled)
            .OrderByDescending(p => p.Id)
            .Select(p => (int?)p.Id)
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("ไม่พบแผน Onboarding ที่ใช้งานอยู่");

        var alreadySubmitted = await db.PulseResponses.AsNoTracking()
            .AnyAsync(r => r.PlanId == planId && r.Moment == moment, ct);
        if (alreadySubmitted)
            throw new ConflictException("คุณได้ส่งแบบสอบถามความรู้สึกในช่วงเวลานี้ไปแล้ว");

        var entity = new PulseResponse
        {
            PlanId = planId,
            Moment = moment,
            Mood = req.Mood,
            Comment = comment,
            WantsContact = req.WantsContact,
            SubmittedAt = time.GetUtcNow(),
        };

        db.PulseResponses.Add(entity);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // กัน Race Condition กรณีกดส่งซ้ำพร้อมกันในรอบ (plan_id, moment) เดียวกัน
            var exists = await db.PulseResponses.AsNoTracking()
                .AnyAsync(r => r.PlanId == planId && r.Moment == moment, ct);
            if (exists)
                throw new ConflictException("คุณได้ส่งแบบสอบถามความรู้สึกในช่วงเวลานี้ไปแล้ว");
            throw;
        }

        return new MyPulseDto(
            entity.Id,
            entity.Moment,
            entity.Mood,
            entity.Comment,
            entity.WantsContact,
            entity.SubmittedAt);
    }

    public async Task<List<HrPulseDto>> ListForHrAsync(PulseMoment? moment = null, CancellationToken ct = default)
    {
        var scopes = await auth.GetHrScopesAsync(ct);
        if (scopes.Count == 0)
            throw new ForbiddenException("เฉพาะฝ่ายบุคคล (HR) เท่านั้นที่ดูข้อมูลความรู้สึกพนักงานได้");

        var hasAll = scopes.Contains(ScopeAuthorizer.AllScopes);
        var query = db.PulseResponses.AsNoTracking().AsQueryable();

        if (!hasAll)
            query = query.Where(r => r.Plan.ScopeId != null && scopes.Contains(r.Plan.ScopeId));

        if (moment.HasValue)
            query = query.Where(r => r.Moment == moment.Value);

        return await query
            .OrderByDescending(r => r.Id)
            .Select(r => new HrPulseDto(
                r.Id,
                r.PlanId,
                r.Plan.NewHireId,
                r.Plan.NewHire.FirstNameTh + " " + r.Plan.NewHire.LastNameTh,
                r.Plan.NewHire.Department,
                r.Plan.ScopeId,
                r.Moment,
                r.Mood,
                r.Comment,
                r.WantsContact,
                r.SubmittedAt))
            .ToListAsync(ct);
    }
}
