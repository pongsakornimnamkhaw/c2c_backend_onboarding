using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Plans;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Infrastructure.Persistence.Seed.Dev;

/// <summary>
/// ข้อมูลทดลองสำหรับเครื่องนักพัฒนาเท่านั้น (Seed:DevData = true) — ชื่อและอีเมลสมมติทั้งหมด
/// รันหลัง ReferenceSeeder · รันซ้ำได้ ไม่เพิ่มแถวซ้ำ
/// </summary>
internal static class DevDataSeeder
{
    private static readonly DateOnly StartDate = new(2027, 2, 1);   // วันตัวอย่างในสเปกหัวข้อ 10.3

    public static void Seed(DbContext db)
    {
        SeedStaff(db);
        SeedFirstDayInfo(db);

        SeedNewHire(db, "HQ", new NewHire
        {
            ManpowerEmployeeId = "DEMO-0001",
            FirstNameTh = "ปาล์ม",
            LastNameTh = "ใจดี",
            PersonalEmail = "palm.demo@example.com",
            EmploymentType = EmploymentType.Permanent,
            StartDate = StartDate,
            Department = "ฝ่ายเทคโนโลยีสารสนเทศ",
            Position = "Frontend Developer",
            WorkLocation = "office",
        }, plan =>
        {
            plan.ManagerEmail = "somchai@example.com";
            plan.ManagerName = "สมชาย หัวหน้าทีม";
            plan.BuddyEmail = "may@example.com";
            plan.BuddyName = "เมย์ พี่เลี้ยง";
            plan.BuddyPosition = "Senior Frontend Developer";
        });

        SeedNewHire(db, "SITE-A", new NewHire
        {
            ManpowerEmployeeId = "DEMO-0002",
            FirstNameTh = "แบงค์",
            LastNameTh = "ตั้งใจ",
            PersonalEmail = "bank.demo@example.com",
            EmploymentType = EmploymentType.Permanent,
            StartDate = StartDate,
            Department = "ฝ่ายวิศวกรรม",
            Position = "Civil Engineer",
            WorkLocation = "site",
        }, plan =>
        {
            plan.ManagerEmail = "vichai@example.com";
            plan.ManagerName = "วิชัย หัวหน้าไซต์";
        });
    }

    private static void SeedStaff(DbContext db)
    {
        var members = db.Set<TeamMember>();
        foreach (var team in db.Set<Team>().ToList())
        {
            var email = $"{team.Code.ToLowerInvariant()}.demo@example.com";
            if (members.Find(team.Id, email) is null)
                members.Add(new TeamMember { TeamId = team.Id, EmployeeEmail = email });
        }

        const string HrEmail = "hr.demo@example.com";
        var roles = db.Set<UserRole>();
        foreach (var (role, scope) in new[] { (Roles.Hr, "HQ"), (Roles.Hr, "SITE-A"), (Roles.TemplateAdmin, "HQ") })
        {
            if (!roles.Any(r => r.EmployeeEmail == HrEmail && r.Role == role && r.ScopeId == scope))
                roles.Add(new UserRole { EmployeeEmail = HrEmail, Role = role, ScopeId = scope });
        }
        db.SaveChanges();
    }

    private static void SeedFirstDayInfo(DbContext db)
    {
        var infos = db.Set<FirstDayInfo>();
        var template = ActiveTemplate(db);
        if (template is null || infos.Any(i => i.TemplateId == template.Id)) return;

        infos.Add(new FirstDayInfo
        {
            TemplateId = template.Id,
            WorkLocation = "office",
            ArrivalTime = new TimeOnly(8, 30),
            Location = "อาคารศุภาลัย ชั้น 12 เคาน์เตอร์ HR",
            DressCode = "ชุดสุภาพ (Smart Casual)",
            ContactNote = "ติดต่อฝ่าย HR ที่เคาน์เตอร์ชั้น 12",
        });
        db.SaveChanges();
    }

    private static void SeedNewHire(DbContext db, string scopeId, NewHire hire, Action<OnboardingPlan> assignPeople)
    {
        var template = ActiveTemplate(db);
        if (template is null || db.Set<NewHire>().Any(n => n.ManpowerEmployeeId == hire.ManpowerEmployeeId)) return;

        var probationDays = template.ProbationDays ?? DueDateCalculator.DefaultProbationDays;
        var plan = new OnboardingPlan
        {
            NewHire = hire,
            TemplateId = template.Id,
            Status = PlanStatus.Active,
            ScopeId = scopeId,
            ProbationDays = template.HasProbation ? probationDays : null,
            ProbationDueDate = template.HasProbation ? DueDateCalculator.ProbationDueDate(hire.StartDate, probationDays) : null,
            // คัดลอกเฉพาะเท่าที่ข้อมูลเดโม่ใช้ (กฎ work_location) — การสร้างแผนจริงเป็นหน้าที่ของ PlanGenerator
            Tasks = [.. template.Tasks
                .Where(t => t.Rules.Count == 0 || t.Rules.Any(r => r.WorkLocation == hire.WorkLocation))
                .OrderBy(t => t.SortOrder)
                .Select(t => Snapshot(t, hire.StartDate))],
        };
        assignPeople(plan);
        db.Add(plan);
        db.SaveChanges();
    }

    private static OnboardingTemplate? ActiveTemplate(DbContext db) => db.Set<OnboardingTemplate>()
        .Include(t => t.Tasks).ThenInclude(t => t.Rules)
        .SingleOrDefault(t => t.EmploymentType == EmploymentType.Permanent && t.IsActive);

    private static PlanTask Snapshot(TemplateTask t, DateOnly startDate) => new()
    {
        SourceTemplateTaskId = t.Id,
        TaskCode = t.TaskCode,
        Title = t.Title,
        Description = t.Description,
        Stage = t.Stage,
        Category = t.Category,
        AssigneeType = t.AssigneeType,
        AssigneeTeamId = t.AssigneeTeamId,
        OffsetDays = t.OffsetDays,
        DueDate = DueDateCalculator.TaskDueDate(startDate, t.OffsetDays),
        IsMandatory = t.IsMandatory,
        IsBlocking = t.IsBlocking,
        AllowManagerEdit = t.AllowManagerEdit,
        RequiresHandover = t.RequiresHandover,
        RequiresUpload = t.RequiresUpload,
        DocumentType = t.DocumentType,
    };
}
