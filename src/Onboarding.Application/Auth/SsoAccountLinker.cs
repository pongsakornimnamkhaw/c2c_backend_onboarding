namespace Onboarding.Application.Auth;

/// <summary>
/// จับคู่ผู้ใช้ SSO (Authentik, OIDC) กับตัวตนในระบบด้วยอีเมลบริษัท: HR (user_roles), ทีม (team_members),
/// หัวหน้า/Buddy ของแผน, หรือน้องใหม่ (company_email) · อีเมลไม่ตรงกับใครเลย = เข้าระบบไม่ได้
/// </summary>
public class SsoAccountLinker
{
    // TODO: ResolveAsync(email) → roles + scopes
}
