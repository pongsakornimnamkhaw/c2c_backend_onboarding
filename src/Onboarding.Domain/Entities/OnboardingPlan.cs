using Onboarding.Domain.Enums;

namespace Onboarding.Domain.Entities;

public class OnboardingPlan
{
    public int Id { get; set; }
    public int NewHireId { get; set; }
    public int? TemplateId { get; set; }                      // null เมื่อ needs_template
    public int? TemplateVersion { get; set; }
    public PlanStatus Status { get; set; }
    public string? ScopeId { get; set; }                      // HQ, SITE-A ... ใช้กรองสิทธิ์ HR
    public string? ManagerEmail { get; set; }
    public string? BuddyEmail { get; set; }
    public int? ProbationDays { get; set; }
    public DateOnly? ProbationDueDate { get; set; }
    public DateTimeOffset? CheckedInAt { get; set; }

    public NewHire NewHire { get; set; } = null!;
    public OnboardingTemplate? Template { get; set; }
    public List<PlanTask> Tasks { get; set; } = [];
    public List<ProbationEvaluation> Evaluations { get; set; } = [];
}
