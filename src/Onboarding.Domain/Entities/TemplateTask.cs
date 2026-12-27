using Onboarding.Domain.Enums;

namespace Onboarding.Domain.Entities;

/// <summary>งานมาตรฐานในแม่แบบ</summary>
public class TemplateTask
{
    public int Id { get; set; }
    public int TemplateId { get; set; }
    public required string TaskCode { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public OnboardingStage Stage { get; set; } = OnboardingStage.PreBoarding;
    public string? Category { get; set; }
    public AssigneeType AssigneeType { get; set; }
    public int? AssigneeTeamId { get; set; }                  // FK → teams.id (บังคับมีค่าเมื่อ AssigneeType = Team)
    public int OffsetDays { get; set; }                       // ติดลบ = ก่อนวันเริ่มงาน
    public bool IsMandatory { get; set; }
    public bool IsBlocking { get; set; }
    public bool AllowManagerEdit { get; set; }
    public bool RequiresHandover { get; set; }
    public bool RequiresUpload { get; set; }
    public string? DocumentType { get; set; }
    public int SortOrder { get; set; }

    public OnboardingTemplate Template { get; set; } = null!;
    public Team? AssigneeTeam { get; set; }
    public List<TemplateTaskRule> Rules { get; set; } = [];
}
