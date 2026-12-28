using Onboarding.Application.Plans;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Infrastructure.Persistence.Seed.Reference;

/// <summary>
/// แม่แบบพนักงานประจำตามตาราง "ตัวอย่าง template พนักงานประจำ (seed)" ในสเปกหัวข้อ 10
/// ค่า is_blocking / is_mandatory และการแยกเอกสารเป็นงานละชนิด สเปกไม่ได้กำหนด เป็นค่าเริ่มต้นที่ HR แก้ได้
/// </summary>
internal static class PermanentTemplate
{
    /// <summary>เงื่อนไข "เฉพาะผู้ที่ต้องใช้/ต้องอบรม" = ปฏิบัติงานที่ไซต์ (สเปกหัวข้อ 10.1)</summary>
    private const string Site = "site";

    private static readonly (string Code, string Name)[] Documents =
    [
        ("id_card", "บัตรประชาชน"),
        ("house_registration", "ทะเบียนบ้าน"),
        ("education_certificate", "วุฒิการศึกษา"),
        ("bank_book", "สมุดบัญชี"),
        ("medical_certificate", "ใบรับรองแพทย์"),
        ("photo", "รูปถ่าย"),
        ("tax_deduction", "เอกสารลดหย่อนภาษี"),
    ];

    public static OnboardingTemplate Build(IReadOnlyDictionary<string, int> teamIds)
    {
        const OnboardingStage PreBoarding = OnboardingStage.PreBoarding;
        const OnboardingStage PreStart = OnboardingStage.PreStart;
        const OnboardingStage FirstDay = OnboardingStage.FirstDay;
        const OnboardingStage FirstMonth = OnboardingStage.FirstMonth;
        const OnboardingStage Probation = OnboardingStage.Probation;

        TemplateTask Task(string code, string title, OnboardingStage stage, int offset, AssigneeType who,
            string? team = null, bool mandatory = true, bool blocking = false, bool handover = false) => new()
        {
            TaskCode = code,
            Title = title,
            Stage = stage,
            OffsetDays = offset,
            AssigneeType = who,
            AssigneeTeamId = team is null ? null : teamIds[team],
            IsMandatory = mandatory,
            IsBlocking = blocking,
            RequiresHandover = handover,
        };

        TemplateTask Upload(string documentType, string name)
        {
            var task = Task($"DOC_{documentType.ToUpperInvariant()}", $"อัปโหลด{name}", PreBoarding, -14, AssigneeType.NewHire);
            task.RequiresUpload = true;
            task.DocumentType = documentType;
            return task;
        }

        TemplateTask SiteOnly(TemplateTask task)
        {
            task.Rules.Add(new TemplateTaskRule { WorkLocation = Site });
            return task;
        }

        List<TemplateTask> tasks =
        [
            .. Documents.Select(d => Upload(d.Code, d.Name)),
            Task("CONTRACT_REVIEW", "ส่งสัญญาจ้างให้ตรวจ", PreBoarding, -14, AssigneeType.Team, "HR"),
            Upload("criminal_check_consent", "ใบยินยอมตรวจประวัติอาชญากรรม"),
            Task("BUDDY_SELECT", "เลือก Buddy", PreBoarding, -10, AssigneeType.Manager, mandatory: false),
            Task("ACCOUNT_SSO", "เปิดอีเมลบริษัทและบัญชี SSO", PreStart, -5, AssigneeType.Team, "IT", blocking: true),
            Task("IT_NOTEBOOK", "รับโน้ตบุ๊กและอุปกรณ์", FirstDay, -5, AssigneeType.Team, "IT", blocking: true, handover: true),
            Task("EMPLOYEE_BADGE", "รับบัตรพนักงานและสิทธิ์เข้าออก", FirstDay, -5, AssigneeType.Team, "ADMIN", blocking: true, handover: true),
            Task("SYSTEM_ACCESS_REQUEST", "ขอสิทธิ์ระบบเฉพาะตำแหน่ง", PreStart, -5, AssigneeType.Manager),
            Task("DESK_SETUP", "เตรียมโต๊ะทำงาน", PreStart, -3, AssigneeType.Manager),
            Task("PAYROLL_REGISTER", "ลงทะเบียนเงินเดือนและประกันสังคม", PreStart, -3, AssigneeType.Team, "PAYROLL"),
            SiteOnly(Task("PPE", "รับอุปกรณ์ป้องกันส่วนบุคคล (PPE)", FirstDay, -3, AssigneeType.Team, "ADMIN", blocking: true, handover: true)),
            Task("DAY1_READINESS", "ตรวจงานที่ขัดขวางวันแรกและยืนยันนัด", PreStart, -1, AssigneeType.Team, "HR"),
            Task("ORIENTATION", "ปฐมนิเทศ", FirstDay, 0, AssigneeType.Team, "TRAINING"),
            Task("FACE_SCAN", "ลงทะเบียน Face Scan", FirstDay, 0, AssigneeType.Team, "ADMIN"),
            Task("PARKING", "สิทธิ์จอดรถ", FirstDay, 0, AssigneeType.Team, "ADMIN", mandatory: false),
            Task("DAY1_CHECK_IN", "รายงานตัวและยืนยันรับของตามรายการที่มีนัด", FirstDay, 0, AssigneeType.NewHire),
            SiteOnly(Task("SAFETY_TRAINING", "บันทึกการอบรมความปลอดภัย", FirstDay, 0, AssigneeType.Team, "SAFETY")),
            Task("BUDDY_WELCOME", "ต้อนรับ พาทัวร์ แนะนำทีม", FirstDay, 0, AssigneeType.Buddy, mandatory: false),
            .. Enumerable.Range(1, 4).Select(week =>
                Task($"TRAINING_WEEK_{week}", $"อบรมสัปดาห์ที่ {week}", FirstMonth, week * 7, AssigneeType.NewHire)),
            Task("DAY30_FOLLOW_UP", "คุยติดตามผลวันที่ 30", FirstMonth, 29, AssigneeType.Manager, mandatory: false),
            Task("PROBATION_OPEN", "เปิดประเมินทดลองงานและแจ้งหัวหน้า", Probation, 111, AssigneeType.System),
            Task("PROBATION_DUE", "ครบกำหนดประเมินทดลองงาน", Probation, 118, AssigneeType.Team, "HR"),
        ];
        for (var i = 0; i < tasks.Count; i++) tasks[i].SortOrder = i + 1;

        return new OnboardingTemplate
        {
            Name = "พนักงานประจำ",
            EmploymentType = EmploymentType.Permanent,
            HasProbation = true,
            ProbationDays = DueDateCalculator.DefaultProbationDays,
            Tasks = tasks,
        };
    }
}
