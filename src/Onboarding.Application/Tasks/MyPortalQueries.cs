using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auth;
using Onboarding.Application.Common;
using Onboarding.Domain.Common;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Tasks;

public sealed record PersonDto(string? Name, string? Email, string? Position);

public sealed record FirstDayDto(string? ArrivalTime, string? Location, string? DressCode, string? ContactNote);

public sealed record MyDocumentDto(int Id, string FileName, DocumentStatus Status, string? RejectReason);

public sealed record MyTaskDto(
    int Id,
    string TaskCode,
    string Title,
    string? Description,
    OnboardingStage Stage,
    string TaskKind,
    AssigneeType AssigneeType,
    string? AssigneeTeamCode,
    string? AssigneeTeamName,
    bool IsMandatory,
    DateOnly DueDate,
    PlanTaskStatus Status,
    bool RequiresUpload,
    string? DocumentType,
    HandoverDto? Handover,
    IReadOnlyList<MyDocumentDto> Documents,
    IReadOnlyList<HistoryEntry> History,
    BlockedDto? Blocked,
    ContactDto? Contact);

public sealed record MyPlanDto(
    int PlanId,
    PlanStatus Status,
    DateTimeOffset? CheckedInAt,
    DateTimeOffset? PdpaAcceptedAt,
    DateOnly? ProbationDueDate,
    EmployeeDto Employee,
    PersonDto Manager,
    PersonDto Buddy,
    FirstDayDto? FirstDayInfo,
    IReadOnlyList<MyTaskDto> Tasks);

public sealed record BenefitDto(string Name, string? Description, int EligibleAfterDays, DateOnly EligibleFrom, bool Eligible);

/// <summary>ข้อมูลของน้องใหม่เอง (โครงตาม docs/FRONTEND_CONTRACT_ALIGNMENT.md ข้อ 5)</summary>
public sealed class MyPortalQueries(IOnboardingDbContext db, NewHireIdentity identity, TimeProvider time)
{
    public async Task<MyPlanDto> GetPlanAsync(CancellationToken ct = default)
    {
        var hireId = await identity.RequireAsync(ct);
        var plan = await db.OnboardingPlans.AsNoTracking()
            .Include(p => p.NewHire)
            .Include(p => p.Tasks).ThenInclude(t => t.AssigneeTeam)
            .Include(p => p.Tasks).ThenInclude(t => t.BlockedWaitingTeam)
            .Include(p => p.Tasks).ThenInclude(t => t.Handover)
            .Include(p => p.Tasks).ThenInclude(t => t.Documents)
            .Where(p => p.NewHireId == hireId && p.Status != PlanStatus.Cancelled)
            .OrderByDescending(p => p.Id)
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("ยังไม่มีแผน Onboarding");

        var infos = await db.FirstDayInfos.AsNoTracking().Where(i => i.TemplateId == plan.TemplateId).ToListAsync(ct);
        var info = infos
            .Where(i => (i.Department is null || i.Department == plan.NewHire.Department)
                && (i.WorkLocation is null || i.WorkLocation == plan.NewHire.WorkLocation))
            .OrderByDescending(i => (i.Department is null ? 0 : 2) + (i.WorkLocation is null ? 0 : 1))
            .FirstOrDefault();

        var history = await TaskQueries.HistoryAsync(db, [.. plan.Tasks.Select(t => t.Id)], ct);

        return new MyPlanDto(
            plan.Id,
            plan.Status,
            BangkokTime.Local(plan.CheckedInAt),
            BangkokTime.Local(plan.NewHire.PdpaAcceptedAt),
            plan.ProbationDueDate,
            TaskQueries.ToEmployee(plan.NewHire),
            new PersonDto(plan.ManagerName, plan.ManagerEmail, null),
            new PersonDto(plan.BuddyName, plan.BuddyEmail, plan.BuddyPosition),
            info is null ? null : new FirstDayDto(
                info.ArrivalTime?.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                info.Location, info.DressCode, info.ContactNote),
            [.. plan.Tasks.OrderBy(t => t.DueDate).ThenBy(t => t.Id).Select(t => new MyTaskDto(
                t.Id, t.TaskCode, t.Title, t.Description, t.Stage, TaskKind.Of(t.RequiresHandover, t.AssigneeType),
                t.AssigneeType, t.AssigneeTeam?.Code, t.AssigneeTeam?.Name, t.IsMandatory, t.DueDate, t.Status,
                t.RequiresUpload, t.DocumentType, TaskQueries.ToHandover(t.Handover),
                [.. t.Documents.OrderBy(d => d.Id).Select(d => new MyDocumentDto(d.Id, d.FileName, d.Status, d.RejectReason))],
                [.. history[t.Id]], TaskQueries.BlockedOf(t), TaskQueries.ContactOf(t, plan)))]);
    }

    /// <summary>แสดงเฉพาะสวัสดิการที่มีกฎรองรับ ไม่คาดเดาวันที่ (สเปกข้อ 6)</summary>
    public async Task<IReadOnlyList<BenefitDto>> GetBenefitsAsync(CancellationToken ct = default)
    {
        var hireId = await identity.RequireAsync(ct);
        var hire = await db.NewHires.AsNoTracking().FirstOrDefaultAsync(n => n.Id == hireId, ct)
            ?? throw new ForbiddenException();
        var today = BangkokTime.Today(time);

        var rules = await db.BenefitRules.AsNoTracking()
            .Where(r => r.EmploymentType == hire.EmploymentType)
            .OrderBy(r => r.EligibleAfterDays).ThenBy(r => r.Id)
            .ToListAsync(ct);

        return [.. rules.Select(r =>
        {
            var from = hire.StartDate.AddDays(r.EligibleAfterDays);
            return new BenefitDto(r.Name, r.Description, r.EligibleAfterDays, from, from <= today);
        })];
    }
}
