using System.Text.RegularExpressions;

namespace Onboarding.Infrastructure.Assistant;

/// <summary>
/// ปิดบังข้อมูลส่วนบุคคลที่มีรูปแบบชัดเจนก่อนส่งคำถามออกไปหา AI ภายนอก
/// ตรวจชื่อคนอื่นในข้อความอิสระไม่ได้ทั้งหมด · ชื่อของผู้ถามเองกันไว้ที่ AssistantService
/// </summary>
public static partial class AiQuestionRedactor
{
    // \d ของ .NET รวมเลขไทยด้วย
    private const string Sep = @"[\s\-.()]{0,2}";

    public static string Redact(string text)
    {
        text = Email().Replace(text, "[อีเมล]");
        text = EmployeeId().Replace(text, "[รหัสพนักงาน]");
        text = NationalId().Replace(text, "[เลขบัตรประชาชน]");
        text = BankAccount().Replace(text, "[เลขบัญชี]");
        return Phone().Replace(text, "[เบอร์โทร]");
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+\s{0,2}@\s{0,2}[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+")]
    private static partial Regex Email();

    // รหัสที่ระบบใช้จริง: MP-xxxxxx (Manpower), EMP-xxx, MPR-xxx, DEMO-xxx
    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:EMP|MPR?|DEMO)[\-_ ]?(?=[A-Z0-9\-]*\d)[A-Z0-9]+(?:-[A-Z0-9]+)*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EmployeeId();

    [GeneratedRegex(@"(?<!\d)\d(?:" + Sep + @"\d){12}(?!\d)")]
    private static partial Regex NationalId();

    [GeneratedRegex(@"(?<!\d)\d{3}[\- ]\d[\- ]\d{5}[\- ]\d(?!\d)")]
    private static partial Regex BankAccount();

    // เบอร์ไทย 9-10 หลัก ขึ้นต้น 0, +66, 66 หรือ 0066 · ไม่นับวันที่ (08-12-2570) และช่วงเวลา (08.30-17.30)
    [GeneratedRegex(
        @"(?<!\d)(?<!\d[\-./])(?!\d{1,2}[\-./]\d{1,2}[\-./]\d{4})(?!\d{1,2}[.:]\d{2}\s*(?:[\-–]|น))" +
        @"\(?(?:(?:(?:\+|[0๐]{2})\s?)?[6๖]{2}" + Sep + @"[0๐]?|[0๐])" + Sep + @"[2-9๒-๙](?:" + Sep + @"\d){7,8}(?!\d)")]
    private static partial Regex Phone();
}
