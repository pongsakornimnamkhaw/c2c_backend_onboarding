using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auditing;
using Onboarding.Application.Common;
using Onboarding.Application.Plans;
using Onboarding.Application.Security;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Templates;

public sealed record TemplateTaskRuleInput(string? Department, string? Position, string? WorkLocation);

public sealed record TemplateTaskInput(
    string TaskCode,
    string Title,
    string? Description,
    OnboardingStage Stage,
    string? Category,
    AssigneeType AssigneeType,
    int? AssigneeTeamId,
    int OffsetDays,
    bool IsMandatory,
    bool IsBlocking,
    bool AllowManagerEdit,
    bool RequiresHandover,
    bool RequiresUpload,
    string? DocumentType,
    int SortOrder,
    IReadOnlyList<TemplateTaskRuleInput> Rules);

public sealed record CreateTemplateVersionRequest(
    string Name,
    EmploymentType EmploymentType,
    bool HasProbation,
    int? ProbationDays,
    bool ActivateImmediately,
    IReadOnlyList<TemplateTaskInput> Tasks);

/// <summary>
/// จัดการแม่แบบ (เฉพาะ TEMPLATE_ADMIN) · แก้แม่แบบ = สร้าง version ใหม่เพื่อไม่กระทบแผนที่สร้างไปแล้ว
/// ประเภทการจ้างละ 1 แม่แบบที่ active
/// </summary>
public sealed class TemplateService(IOnboardingDbContext db, ScopeAuthorizer auth, AuditTrail audit)
{
    public async Task<List<OnboardingTemplate>> ListAsync(EmploymentType? employmentType = null, bool activeOnly = false, CancellationToken ct = default)
    {
        await auth.RequireHrOrTemplateAdminAsync(ct);
        var query = db.OnboardingTemplates.AsNoTracking()
            .Include(t => t.Tasks.OrderBy(x => x.SortOrder))
            .ThenInclude(x => x.Rules)
            .AsQueryable();

        if (employmentType.HasValue) query = query.Where(t => t.EmploymentType == employmentType.Value);
        if (activeOnly) query = query.Where(t => t.IsActive);

        return await query
            .OrderBy(t => t.EmploymentType)
            .ThenByDescending(t => t.Version)
            .ToListAsync(ct);
    }

    public async Task<OnboardingTemplate> CreateVersionAsync(CreateTemplateVersionRequest req, CancellationToken ct = default)
    {
        await auth.RequireTemplateAdminAsync(ct);
        if (string.IsNullOrWhiteSpace(req.Name))
            throw Invalid.Field("name", "กรุณาระบุชื่อแม่แบบ");
        if (req.Tasks is null)
            throw Invalid.Field("tasks", "กรุณาระบุรายการงานของแม่แบบ");
        ValidateTasks(req.Tasks);

        if (req.HasProbation && (req.ProbationDays ?? DueDateCalculator.DefaultProbationDays) <= 0)
            throw new DomainException("จำนวนวันทดลองงานต้องมากกว่า 0 วัน");

        var existingVersions = await db.OnboardingTemplates
            .Where(t => t.EmploymentType == req.EmploymentType)
            .ToListAsync(ct);

        var nextVersion = existingVersions.Count == 0 ? 1 : existingVersions.Max(t => t.Version) + 1;

        if (req.ActivateImmediately)
        {
            foreach (var old in existingVersions.Where(t => t.IsActive))
                old.IsActive = false;
        }

        var template = new OnboardingTemplate
        {
            Name = req.Name.Trim(),
            EmploymentType = req.EmploymentType,
            Version = nextVersion,
            IsActive = req.ActivateImmediately,
            HasProbation = req.HasProbation,
            ProbationDays = req.HasProbation ? (req.ProbationDays ?? DueDateCalculator.DefaultProbationDays) : null,
            Tasks = req.Tasks.Select(t => new TemplateTask
            {
                TaskCode = t.TaskCode.Trim(),
                Title = t.Title.Trim(),
                Description = t.Description,
                Stage = t.Stage,
                Category = t.Category,
                AssigneeType = t.AssigneeType,
                AssigneeTeamId = t.AssigneeType == AssigneeType.Team ? t.AssigneeTeamId : null,
                OffsetDays = t.OffsetDays,
                IsMandatory = t.IsMandatory,
                IsBlocking = t.IsBlocking,
                AllowManagerEdit = t.IsMandatory ? false : t.AllowManagerEdit,
                RequiresHandover = t.RequiresHandover,
                RequiresUpload = t.RequiresUpload,
                DocumentType = t.DocumentType,
                SortOrder = t.SortOrder,
                Rules = (t.Rules ?? []).Select(r => new TemplateTaskRule
                {
                    Department = r.Department,
                    Position = r.Position,
                    WorkLocation = r.WorkLocation,
                }).ToList(),
            }).ToList(),
        };

        db.OnboardingTemplates.Add(template);
        await db.SaveChangesAsync(ct);

        audit.Record("template_version_created", "onboarding_templates", template.Id, after: new
        {
            template.Name,
            template.EmploymentType,
            template.Version,
            template.IsActive,
            TaskCount = template.Tasks.Count,
        });
        await db.SaveChangesAsync(ct);

        return template;
    }

    public async Task ActivateAsync(int templateId, CancellationToken ct = default)
    {
        await auth.RequireTemplateAdminAsync(ct);

        var target = await db.OnboardingTemplates.FirstOrDefaultAsync(t => t.Id == templateId, ct)
            ?? throw new NotFoundException("ไม่พบแม่แบบที่ต้องการเปิดใช้งาน");

        var activeOthers = await db.OnboardingTemplates
            .Where(t => t.EmploymentType == target.EmploymentType && t.IsActive && t.Id != templateId)
            .ToListAsync(ct);

        foreach (var other in activeOthers) other.IsActive = false;
        target.IsActive = true;

        audit.Record("template_activated", "onboarding_templates", target.Id, after: new { target.EmploymentType, target.Version });
        await db.SaveChangesAsync(ct);
    }

    private static void ValidateTasks(IReadOnlyList<TemplateTaskInput> tasks)
    {
        var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tasks)
        {
            if (t is null)
                throw Invalid.Field("tasks", "รายการงานในแม่แบบไม่ถูกต้อง");
            if (string.IsNullOrWhiteSpace(t.TaskCode))
                throw new DomainException("รหัสงาน (task_code) ห้ามว่าง");
            if (string.IsNullOrWhiteSpace(t.Title))
                throw Invalid.Field("tasks", $"ชื่องานของ '{t.TaskCode}' ห้ามว่าง");
            if (!seenCodes.Add(t.TaskCode.Trim()))
                throw new DomainException($"พบรหัสงานซ้ำในแม่แบบเดียวกัน: {t.TaskCode}");
            if (t.IsBlocking && !t.IsMandatory)
                throw new DomainException($"งาน '{t.TaskCode}' ที่ขวางวันแรกต้องเป็นงานบังคับ (is_mandatory) ด้วย");
            if (t.AssigneeType == AssigneeType.Team && t.AssigneeTeamId is null)
                throw new DomainException($"งาน '{t.TaskCode}' ที่มอบหมายให้ทีมต้องระบุรหัสทีม");
            if (t.AssigneeType != AssigneeType.Team && t.AssigneeTeamId is not null)
                throw new DomainException($"งาน '{t.TaskCode}' ที่ไม่ใช่งานของทีมต้องไม่ระบุรหัสทีม");
        }
    }
}
