using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Common;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Auth;

/// <summary>ค่ากำหนดของ magic link และ session น้องใหม่ (สเปกหัวข้อ 14–15) — อ่านจาก section "Auth" ใน appsettings</summary>
public class AuthOptions
{
    public int MagicLinkLifetimeMinutes { get; set; } = 15;
    public int SessionDays { get; set; } = 7;
    public int MagicLinkRequestsPerHour { get; set; } = 3;
}

public sealed record MagicLinkSession(int NewHireId, string Email, DateTimeOffset ExpiresAt, bool PdpaAccepted);

/// <summary>
/// ออกลิงก์ครั้งเดียวให้น้องใหม่ · เก็บเฉพาะ hash · ใช้ได้เมื่อยังไม่หมดอายุ ยังไม่เคยใช้ และแผนไม่ถูกยกเลิก ·
/// ขอได้สูงสุด 3 ครั้ง/ชั่วโมง จนถึง 7 วันหลังวันเริ่มงาน
/// อีเมลลิงก์ส่งตรง ไม่ผ่าน outbox เพราะ payload ของ outbox จะเก็บลิงก์เต็มลงฐานข้อมูล
/// </summary>
public sealed class MagicLinkService(
    IOnboardingDbContext db,
    ITokenHasher hasher,
    IEmailSender emailSender,
    TimeProvider time,
    IOptions<AuthOptions> authOptions,
    IOptions<AppOptions> appOptions,
    NewHireIdentity identity,
    ILogger<MagicLinkService> logger)
{
    public const int ClosedDaysAfterStart = 7;

    /// <summary>ไม่บอกผู้ขอว่าอีเมลมีอยู่ในระบบหรือไม่: ทุกกรณีจบเงียบ ๆ</summary>
    public async Task RequestAsync(string email, CancellationToken ct = default)
    {
        var normalized = email.Trim().ToLowerInvariant();
        var earliestStart = BangkokTime.Today(time).AddDays(-ClosedDaysAfterStart);

        var hire = await db.NewHires.AsNoTracking()
            .Where(n => n.PersonalEmail != null && n.PersonalEmail.ToLower() == normalized && n.StartDate >= earliestStart)
            .Where(n => n.Plans.Any(p => p.Status != PlanStatus.Cancelled))
            .OrderByDescending(n => n.StartDate)
            .FirstOrDefaultAsync(ct);
        if (hire is null) return;

        var options = authOptions.Value;
        var now = time.GetUtcNow();
        var lifetime = TimeSpan.FromMinutes(options.MagicLinkLifetimeMinutes);

        // ตารางไม่มีเวลาที่ออกโทเคน จึงนับจาก expires_at - อายุโทเคน
        var expiries = await db.MagicLinkTokens.AsNoTracking()
            .Where(t => t.NewHireId == hire.Id)
            .Select(t => t.ExpiresAt)
            .ToListAsync(ct);
        if (expiries.Count(e => e - lifetime > now.AddHours(-1)) >= options.MagicLinkRequestsPerHour) return;

        var token = hasher.GenerateToken();
        db.MagicLinkTokens.Add(new MagicLinkToken { NewHireId = hire.Id, TokenHash = hasher.Hash(token), ExpiresAt = now + lifetime });
        await db.SaveChangesAsync(ct);

        var link = $"{appOptions.Value.FrontendBaseUrl.TrimEnd('/')}/welcome?token={Uri.EscapeDataString(token)}";
        var body = $"<p>สวัสดีคุณ{WebUtility.HtmlEncode(hire.FirstNameTh)}</p>"
            + $"<p><a href=\"{link}\">เข้าสู่ระบบ Onboarding</a></p>"
            + $"<p>ลิงก์ใช้ได้ครั้งเดียวภายใน {options.MagicLinkLifetimeMinutes} นาที</p>";
        try
        {
            await emailSender.SendAsync(hire.PersonalEmail!, "ลิงก์เข้าสู่ระบบ Onboarding", body, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // ห้าม log ข้อความของ exception เพราะอาจมีอีเมลหรือลิงก์
            logger.LogError("ส่งอีเมล magic link ไม่สำเร็จ new_hire {NewHireId}: {ErrorType}", hire.Id, ex.GetType().Name);
        }
    }

    /// <returns>null = ลิงก์ใช้ไม่ได้ (ไม่บอกสาเหตุ)</returns>
    public async Task<MagicLinkSession?> VerifyAsync(string token, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;

        var hash = hasher.Hash(token);
        var now = time.GetUtcNow();
        var row = await db.MagicLinkTokens.AsNoTracking()
            .Where(t => t.TokenHash == hash)
            .Select(t => new { t.Id, t.NewHireId, t.ExpiresAt, t.UsedAt, t.NewHire.PersonalEmail, t.NewHire.PdpaAcceptedAt })
            .FirstOrDefaultAsync(ct);

        if (row is null || row.UsedAt is not null || row.ExpiresAt <= now || row.PersonalEmail is null
            || !await IsSessionActiveAsync(row.NewHireId, ct))
            return null;

        // จองโทเคนแบบ atomic: กดพร้อมกันสองครั้งได้ session เดียว
        var claimed = await db.MagicLinkTokens
            .Where(t => t.Id == row.Id && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct);
        if (claimed == 0) return null;

        return new MagicLinkSession(row.NewHireId, row.PersonalEmail, now.AddDays(authOptions.Value.SessionDays), row.PdpaAcceptedAt is not null);
    }

    /// <summary>ยกเลิกแผนแล้ว session เดิมต้องใช้ไม่ได้ (สเปกข้อ 10.4 และ T10)</summary>
    public Task<bool> IsSessionActiveAsync(int newHireId, CancellationToken ct = default)
        => db.OnboardingPlans.AsNoTracking().AnyAsync(p => p.NewHireId == newHireId && p.Status != PlanStatus.Cancelled, ct);

    public async Task<DateTimeOffset> AcceptPdpaAsync(CancellationToken ct = default)
    {
        var id = await identity.RequireAsync(ct);
        var hire = await db.NewHires.FirstOrDefaultAsync(n => n.Id == id, ct) ?? throw new ForbiddenException();
        if (hire.PdpaAcceptedAt is null)
        {
            hire.PdpaAcceptedAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }
        return hire.PdpaAcceptedAt.Value;
    }
}
