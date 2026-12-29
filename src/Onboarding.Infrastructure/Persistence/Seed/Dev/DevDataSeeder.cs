using System.Text.Json;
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

    /// <summary>เริ่มงานก่อนวันนำเสนอราว 110 วัน จึงมีผลรอบ 45/90 แล้วและรอตัดสินผล (ครบ 17 ม.ค. 2027)</summary>
    private static readonly DateOnly ReviewedStartDate = new(2026, 9, 21);
    private const string ReviewedEmployeeId = "DEMO-0003";

    public static void Seed(DbContext db)
    {
        SeedStaff(db);
        SeedFirstDayInfo(db);
        SeedBenefitRules(db);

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

        SeedReviewedHire(db);
    }

    /// <summary>ข้อมูลจำลอง: พนักงานที่ผ่านรอบ 45 และ 90 แล้ว ใช้สาธิตหน้าพัฒนาการ</summary>
    private static void SeedReviewedHire(DbContext db)
    {
        if (db.Set<NewHire>().Any(n => n.ManpowerEmployeeId == ReviewedEmployeeId)) return;

        SeedNewHire(db, "HQ", new NewHire
        {
            ManpowerEmployeeId = ReviewedEmployeeId,
            FirstNameTh = "ฟ้า",
            LastNameTh = "ก้าวหน้า",
            PersonalEmail = "fah.demo@example.com",
            CompanyEmail = "fah@example.com",
            EmploymentType = EmploymentType.Permanent,
            StartDate = ReviewedStartDate,
            Department = "ฝ่ายจัดซื้อ",
            Position = "เจ้าหน้าที่จัดซื้อ",
            WorkLocation = "office",
        }, plan =>
        {
            plan.ManagerEmail = "somchai@example.com";
            plan.ManagerName = "สมชาย หัวหน้าทีม";
            plan.BuddyEmail = "may@example.com";
            plan.BuddyName = "เมย์ พี่เลี้ยง";
            plan.CheckedInAt = At(ReviewedStartDate);

            // งานก่อนช่วงทดลองงานจบแล้วทั้งหมด
            foreach (var task in plan.Tasks.Where(t => t.Stage != OnboardingStage.Probation))
                Finish(task, At(task.DueDate));

            plan.Reviews =
            [
                Review(ReviewCheckpoint.Day45, ReviewerType.Manager, [3, 2, 4, 3],
                    """
                    [{"criterion":"การเรียนรู้และปรับตัว","action":"ฝึกออกใบสั่งซื้อในระบบด้วยตัวเองสัปดาห์ละ 5 ใบ","helper":"เมย์ พี่เลี้ยง"}]
                    """),
                Review(ReviewCheckpoint.Day45, ReviewerType.Self, [3, 3, 4, 4]),
                Review(ReviewCheckpoint.Day90, ReviewerType.Manager, [4, 4, 4, 3]),
                Review(ReviewCheckpoint.Day90, ReviewerType.Self, [4, 4, 4, 4]),
            ];
        });
    }

    private static DateTimeOffset At(DateOnly date) => new(date.ToDateTime(new TimeOnly(2, 0)), TimeSpan.Zero);   // 09:00 ไทย

    private static void Finish(PlanTask task, DateTimeOffset at)
    {
        task.Start();
        if (task.RequiresHandover)
        {
            task.MarkReadyForPickup();
            task.Receive("fah@example.com", at);
        }
        else
        {
            task.Complete("demo-seed", at);
        }
    }

    private static ProgressReview Review(ReviewCheckpoint checkpoint, ReviewerType by, int[] scores, string focus = "[]")
    {
        // ชื่อหัวข้อตรงกับที่หน้าเว็บใช้
        string[] names = ["คุณภาพของงาน", "การเรียนรู้และปรับตัว", "การทำงานร่วมกับทีม", "ความรับผิดชอบและวินัย"];
        var criteria = names.Select((name, i) => new
        {
            name,
            score = scores[i],
            evidence = by == ReviewerType.Manager ? "ข้อมูลจำลองสำหรับสาธิต" : null,
        });
        var day = checkpoint == ReviewCheckpoint.Day45 ? 45 : 90;
        return new ProgressReview
        {
            Checkpoint = checkpoint,
            Reviewer = by,
            Criteria = JsonSerializer.Serialize(criteria),
            Focus = focus,
            SubmittedBy = by == ReviewerType.Manager ? "somchai@example.com" : "fah@example.com",
            SubmittedAt = At(ReviewedStartDate.AddDays(day - 1)),
        };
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

        SeedTeamContacts(db);

        const string HrEmail = "hr.demo@example.com";
        var roles = db.Set<UserRole>();
        foreach (var (role, scope) in new[] { (Roles.Hr, "HQ"), (Roles.Hr, "SITE-A"), (Roles.TemplateAdmin, "HQ") })
        {
            if (!roles.Any(r => r.EmployeeEmail == HrEmail && r.Role == role && r.ScopeId == scope))
                roles.Add(new UserRole { EmployeeEmail = HrEmail, Role = role, ScopeId = scope });
        }
        db.SaveChanges();
    }

    /// <summary>ผู้ติดต่อของแต่ละฝ่าย (ข้อมูลจำลอง) — ใส่เฉพาะฝ่ายที่ยังว่าง ไม่ทับค่าที่แก้ไว้</summary>
    private static void SeedTeamContacts(DbContext db)
    {
        (string Code, string Name, string Note)[] contacts =
        [
            ("HR", "มิน ใจงาม", "HR ต่อ 101 (ข้อมูลจำลอง)"),
            ("IT", "สมพงษ์ รักดี", "IT Helpdesk ต่อ 401 (ข้อมูลจำลอง)"),
            ("ADMIN", "วิไล ศรีงาม", "ธุรการ ต่อ 120 (ข้อมูลจำลอง)"),
            ("PAYROLL", "ศิริพร มั่นคง", "Payroll ต่อ 230 (ข้อมูลจำลอง)"),
            ("SAFETY", "ประเสริฐ ปลอดภัย", "จป. ต่อ 140 (ข้อมูลจำลอง)"),
            ("TRAINING", "นภา ใฝ่รู้", "ฝ่ายฝึกอบรม ต่อ 150 (ข้อมูลจำลอง)"),
        ];
        foreach (var team in db.Set<Team>().Where(t => t.ContactName == null).ToList())
        {
            var contact = contacts.FirstOrDefault(c => c.Code == team.Code);
            if (contact.Code is null) continue;
            team.ContactName = contact.Name;
            team.ContactNote = contact.Note;
        }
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

    /// <summary>สวัสดิการตัวอย่างของพนักงานประจำ (ข้อมูลจำลอง ไม่ใช่นโยบายบริษัท) — ใส่เฉพาะเมื่อยังไม่มีกฎใด ๆ ไม่ทับของที่ตั้งไว้</summary>
    private static void SeedBenefitRules(DbContext db)
    {
        var rules = db.Set<BenefitRule>();
        if (rules.Any()) return;

        // ชื่อและจำนวนวันตรงกับข้อมูลจำลองของหน้าเว็บ
        (string Name, int EligibleAfterDays, string Description)[] samples =
        [
            ("ประกันสังคม", 0, "Payroll ลงทะเบียนให้ภายในเดือนแรก"),
            ("ประกันสุขภาพกลุ่ม", 0, "ค่ารักษาผู้ป่วยในและผู้ป่วยนอก"),
            ("ลาพักร้อน", 119, "เริ่มสะสมสิทธิ์หลังผ่านทดลองงาน"),
            ("กองทุนสำรองเลี้ยงชีพ", 119, "บริษัทสมทบตามอายุงาน"),
        ];
        rules.AddRange(samples.Select(s => new BenefitRule
        {
            Name = s.Name,
            EmploymentType = EmploymentType.Permanent,
            EligibleAfterDays = s.EligibleAfterDays,
            Description = $"ข้อมูลจำลอง · {s.Description}",
        }));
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
