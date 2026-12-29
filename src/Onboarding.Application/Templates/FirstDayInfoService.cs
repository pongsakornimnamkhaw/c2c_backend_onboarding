using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Security;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;

namespace Onboarding.Application.Templates;

public sealed record FirstDayInfoRequest(
    int? TemplateId,
    string? Department,
    string? WorkLocation,
    TimeOnly? ArrivalTime,
    string? Location,
    string? DressCode,
    string? ContactNote);

/// <summary>ข้อมูลวันแรก (เวลารายงานตัว จุดนัดพบ การแต่งกาย ผู้ติดต่อ) · เลือกตาม template + work_location + department</summary>
public sealed class FirstDayInfoService(IOnboardingDbContext db, ScopeAuthorizer auth)
{
    public async Task<List<FirstDayInfo>> ListAsync(CancellationToken ct = default)
    {
        await auth.RequireHrOrTemplateAdminAsync(ct);
        return await db.FirstDayInfos.AsNoTracking().OrderBy(f => f.Id).ToListAsync(ct);
    }

    public async Task<FirstDayInfo> CreateAsync(FirstDayInfoRequest req, CancellationToken ct = default)
    {
        await auth.RequireTemplateAdminAsync(ct);
        var info = new FirstDayInfo
        {
            TemplateId = req.TemplateId,
            Department = req.Department,
            WorkLocation = req.WorkLocation,
            ArrivalTime = req.ArrivalTime,
            Location = req.Location,
            DressCode = req.DressCode,
            ContactNote = req.ContactNote,
        };
        db.FirstDayInfos.Add(info);
        await db.SaveChangesAsync(ct);
        return info;
    }

    public async Task<FirstDayInfo> UpdateAsync(int id, FirstDayInfoRequest req, CancellationToken ct = default)
    {
        await auth.RequireTemplateAdminAsync(ct);
        var info = await db.FirstDayInfos.FirstOrDefaultAsync(f => f.Id == id, ct)
            ?? throw new NotFoundException("ไม่พบข้อมูลวันแรกที่ต้องการแก้ไข");

        info.TemplateId = req.TemplateId;
        info.Department = req.Department;
        info.WorkLocation = req.WorkLocation;
        info.ArrivalTime = req.ArrivalTime;
        info.Location = req.Location;
        info.DressCode = req.DressCode;
        info.ContactNote = req.ContactNote;
        await db.SaveChangesAsync(ct);
        return info;
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        await auth.RequireTemplateAdminAsync(ct);
        var info = await db.FirstDayInfos.FirstOrDefaultAsync(f => f.Id == id, ct)
            ?? throw new NotFoundException("ไม่พบข้อมูลวันแรกที่ต้องการลบ");

        db.FirstDayInfos.Remove(info);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>เลือกรายการที่เจาะจงที่สุดก่อน (คะแนนความตรง: template + department + workLocation)</summary>
    public async Task<FirstDayInfo?> ResolveForAsync(int? templateId, string? department, string? workLocation, CancellationToken ct = default)
    {
        var candidates = await db.FirstDayInfos.AsNoTracking().ToListAsync(ct);
        return SelectBest(candidates, templateId, department, workLocation);
    }

    public static FirstDayInfo? SelectBest(IEnumerable<FirstDayInfo> candidates, int? templateId, string? department, string? workLocation)
        => candidates
            .Where(c =>
                (c.TemplateId is null || c.TemplateId == templateId) &&
                (c.Department is null || string.Equals(c.Department, department, StringComparison.OrdinalIgnoreCase)) &&
                (c.WorkLocation is null || string.Equals(c.WorkLocation, workLocation, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(c =>
                (c.TemplateId is not null ? 4 : 0) +
                (c.Department is not null ? 2 : 0) +
                (c.WorkLocation is not null ? 1 : 0))
            .FirstOrDefault();
}
