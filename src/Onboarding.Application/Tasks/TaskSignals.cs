using Onboarding.Application.Common;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Tasks;

public sealed record BlockedDto(string Reason, string? WaitingOnTeamName, DateTimeOffset At);

public sealed record ContactDto(string Name, string? Note);

/// <summary>
/// "ติดอะไร รอใคร ติดต่อใคร" ของงานหนึ่งรายการ — ทุก API ที่คืนงานใช้ที่นี่ที่เดียว (TEAM_PLAN ข้อ 4)
/// รับเป็นค่าเดี่ยว เพื่อเรียกจาก projection ของ EF ได้ด้วย
/// </summary>
public static class TaskSignals
{
    public static BlockedDto? Blocked(string? reason, string? waitingOnTeamName, DateTimeOffset? at)
        => at is null ? null : new(reason ?? "", waitingOnTeamName, BangkokTime.Local(at)!.Value);

    /// <summary>ผู้ติดต่อของผู้รับผิดชอบงาน · งานของพนักงานเองหรือของระบบไม่มีผู้ติดต่อ</summary>
    public static ContactDto? Contact(
        AssigneeType assigneeType,
        string? teamContactName,
        string? teamContactNote,
        string? managerName,
        string? managerEmail,
        string? buddyName,
        string? buddyEmail)
        => assigneeType switch
        {
            AssigneeType.Team => Person(teamContactName, null, teamContactNote),
            AssigneeType.Manager => Person(managerName, managerEmail, managerEmail),
            AssigneeType.Buddy => Person(buddyName, buddyEmail, buddyEmail),
            _ => null,
        };

    private static ContactDto? Person(string? name, string? fallbackName, string? note)
        => (name ?? fallbackName) is { Length: > 0 } shown ? new(shown, note) : null;
}
