using Onboarding.Domain.Enums;

namespace Onboarding.Application.Tasks;

/// <summary>ค่า taskKind ที่ frontend ใช้ (docs/FRONTEND_CONTRACT_ALIGNMENT.md ข้อ 3)</summary>
public static class TaskKind
{
    public static string Of(bool requiresHandover, AssigneeType assignee)
        => requiresHandover ? "handover" : assignee == AssigneeType.NewHire ? "self" : "action";
}
