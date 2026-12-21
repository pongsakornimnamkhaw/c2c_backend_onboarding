namespace Onboarding.Application.Security;

/// <summary>
/// ตรวจสิทธิ์ฝั่งเซิร์ฟเวอร์จาก user_roles (role + scope_id) · team_members · หัวหน้า/Buddy ของแผน
/// ไม่มีสิทธิ์ให้ตอบ 403 โดยไม่เปิดเผยว่ามี resource หรือไม่
/// </summary>
public class ScopeAuthorizer
{
    // TODO: CanViewPlan / CanEditTask / CanReviewDocument / CanManageTemplates
}
