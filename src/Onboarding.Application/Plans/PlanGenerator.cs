using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auditing;
using Onboarding.Application.Security;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Plans;

/// <summary>
/// สร้างแผนรายคนจาก template (สเปกหัวข้อ 10.1 และ 14):
/// เลือก template ที่ active ตาม employment_type → เลือกงานด้วย TaskRuleMatcher → snapshot เป็น plan_tasks
/// </summary>
public sealed class PlanGenerator(IOnboardingDbContext db, ScopeAuthorizer auth, AuditTrail audit)
{
    public async Task<OnboardingPlan> GenerateAsync(
        int newHireId,
        string? managerEmail = null,
        string? managerName = null,
        string? scopeId = null,
        CancellationToken ct = default)
    {
        var hire = await db.NewHires.FirstOrDefaultAsync(n => n.Id == newHireId, ct)
            ?? throw new NotFoundException("ไม่พบข้อมูลพนักงานใหม่");

        var hasActivePlan = await db.OnboardingPlans.AnyAsync(
            p => p.NewHireId == newHireId && p.Status != PlanStatus.Completed && p.Status != PlanStatus.Cancelled, ct);
        if (hasActivePlan)
            throw new ConflictException("พนักงานคนนี้มีแผนที่กำลังดำเนินการอยู่แล้ว");

        var plan = new OnboardingPlan
        {
            NewHireId = hire.Id,
            ScopeId = scopeId ?? hire.WorkLocation,
            ManagerEmail = managerEmail,
            ManagerName = managerName,
            Status = PlanStatus.NeedsTemplate,
        };

        await PopulateFromActiveTemplateAsync(plan, hire, ct);
        db.OnboardingPlans.Add(plan);
        await db.SaveChangesAsync(ct);

        audit.Record("plan_generated", "onboarding_plans", plan.Id, after: new
        {
            plan.NewHireId,
            plan.TemplateId,
            plan.Status,
            TaskCount = plan.Tasks.Count,
        });
        await db.SaveChangesAsync(ct);

        return plan;
    }

    /// <summary>ให้ HR กดสร้าง/ยืนยันแผนใหม่หลังตั้งแม่แบบหรือเติมข้อมูลที่ขาดแล้ว (สเปกข้อ 14)</summary>
    public async Task<OnboardingPlan> RegenerateAsync(int planId, CancellationToken ct = default)
    {
        auth.RequireAuthenticatedEmail();

        var plan = await db.OnboardingPlans
            .Include(p => p.NewHire)
            .Include(p => p.Tasks)
            .FirstOrDefaultAsync(p => p.Id == planId, ct)
            ?? throw new ForbiddenException();

        await auth.RequireHrScopeAsync(plan.ScopeId, ct);

        if (plan.Status is not (PlanStatus.NeedsTemplate or PlanStatus.NeedsReview))
            throw new DomainException("สร้างแผนใหม่ได้เฉพาะแผนสถานะ needs_template หรือ needs_review เท่านั้น");

        if (plan.Tasks.Count > 0)
            db.PlanTasks.RemoveRange(plan.Tasks);
        plan.Tasks.Clear();

        await PopulateFromActiveTemplateAsync(plan, plan.NewHire, ct);

        audit.Record("plan_regenerated", "onboarding_plans", plan.Id, after: new
        {
            plan.TemplateId,
            plan.Status,
            TaskCount = plan.Tasks.Count,
        });
        await db.SaveChangesAsync(ct);

        return plan;
    }

    private async Task PopulateFromActiveTemplateAsync(OnboardingPlan plan, NewHire hire, CancellationToken ct)
    {
        var template = await db.OnboardingTemplates.AsNoTracking()
            .Include(t => t.Tasks)
            .ThenInclude(x => x.Rules)
            .FirstOrDefaultAsync(t => t.EmploymentType == hire.EmploymentType && t.IsActive, ct);

        if (template is null)
        {
            plan.TemplateId = null;
            plan.Status = PlanStatus.NeedsTemplate;
            return;
        }

        plan.TemplateId = template.Id;
        if (template.HasProbation)
        {
            var days = template.ProbationDays ?? DueDateCalculator.DefaultProbationDays;
            plan.ProbationDays = days;
            plan.ProbationDueDate = DueDateCalculator.ProbationDueDate(hire.StartDate, days);
        }
        else
        {
            plan.ProbationDays = null;
            plan.ProbationDueDate = null;
        }

        var match = TaskRuleMatcher.Evaluate(template.Tasks, hire);
        plan.Status = match.NeedsReview ? PlanStatus.NeedsReview : PlanStatus.Active;

        foreach (var src in match.MatchedTasks)
        {
            plan.Tasks.Add(new PlanTask
            {
                SourceTemplateTaskId = src.Id,
                TaskCode = src.TaskCode,
                Title = src.Title,
                Description = src.Description,
                Stage = src.Stage,
                Category = src.Category,
                AssigneeType = src.AssigneeType,
                AssigneeTeamId = src.AssigneeTeamId,
                AssigneeEmail = ResolveAssigneeEmail(src.AssigneeType, plan, hire),
                OffsetDays = src.OffsetDays,
                DueDate = DueDateCalculator.TaskDueDate(hire.StartDate, src.OffsetDays),
                IsMandatory = src.IsMandatory,
                IsBlocking = src.IsBlocking,
                AllowManagerEdit = src.AllowManagerEdit,
                RequiresHandover = src.RequiresHandover,
                RequiresUpload = src.RequiresUpload,
                DocumentType = src.DocumentType,
            });
        }
    }

    private static string? ResolveAssigneeEmail(AssigneeType type, OnboardingPlan plan, NewHire hire) => type switch
    {
        AssigneeType.Manager => plan.ManagerEmail,
        AssigneeType.Buddy => plan.BuddyEmail,
        // ไม่ใช้อีเมลส่วนตัว: ค่านี้ถูกบันทึกลง audit_logs (PII) · เจ้าของงานของน้องใหม่หาได้จากแผน
        AssigneeType.NewHire => hire.CompanyEmail,
        _ => null,
    };
}
