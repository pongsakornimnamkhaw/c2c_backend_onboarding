using Microsoft.EntityFrameworkCore;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Infrastructure.Persistence.Seed.Reference;

/// <summary>ข้อมูลที่ทุก environment (รวม Production) ต้องมี — รันซ้ำได้ เพิ่มเฉพาะส่วนที่ยังไม่มี ไม่ทับค่าที่ HR แก้</summary>
internal static class ReferenceSeeder
{
    /// <summary>ฝ่ายรับงาน (สเปกหัวข้อ 8.1) — ชื่อแก้ภายหลังได้ โค้ดอ้างด้วย Code</summary>
    private static readonly (string Code, string Name)[] Teams =
    [
        ("IT", "ฝ่ายเทคโนโลยีสารสนเทศ"),
        ("ADMIN", "ฝ่ายธุรการ"),
        ("PAYROLL", "ฝ่ายเงินเดือน"),
        ("SAFETY", "จป. (ความปลอดภัยในการทำงาน)"),
        ("TRAINING", "ฝ่ายฝึกอบรม"),
        ("HR", "ฝ่ายทรัพยากรบุคคล"),
    ];

    public static void Seed(DbContext db)
    {
        var teams = db.Set<Team>();
        var existing = teams.Select(t => t.Code).ToHashSet();
        teams.AddRange(Teams
            .Where(t => !existing.Contains(t.Code))
            .Select(t => new Team { Code = t.Code, Name = t.Name }));
        db.SaveChanges();

        // มีแม่แบบประเภทนี้แล้ว (ทุกเวอร์ชัน) = HR เป็นเจ้าของข้อมูล ไม่แตะอีก
        var templates = db.Set<OnboardingTemplate>();
        if (templates.Any(t => t.EmploymentType == EmploymentType.Permanent)) return;
        templates.Add(PermanentTemplate.Build(teams.ToDictionary(t => t.Code, t => t.Id)));
        db.SaveChanges();
    }
}
