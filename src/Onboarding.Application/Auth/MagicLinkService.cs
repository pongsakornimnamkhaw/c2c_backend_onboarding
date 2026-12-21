namespace Onboarding.Application.Auth;

/// <summary>ค่ากำหนดของ magic link และ session น้องใหม่ (สเปกหัวข้อ 14–15) — อ่านจาก section "Auth" ใน appsettings</summary>
public class AuthOptions
{
    public int MagicLinkLifetimeMinutes { get; set; } = 15;
    public int SessionDays { get; set; } = 7;
    public int MagicLinkRequestsPerHour { get; set; } = 3;
}

/// <summary>
/// ออกลิงก์ครั้งเดียวให้น้องใหม่ที่ยังไม่มีอีเมลบริษัท · เก็บเฉพาะ hash (ITokenHasher) ·
/// ใช้ได้ต่อเมื่อยังไม่หมดอายุ ยังไม่เคยใช้ และแผนยังไม่ถูกยกเลิก · ใช้สำเร็จแล้วบันทึก used_at ทันที ·
/// ขอลิงก์ใหม่ได้สูงสุด 3 ครั้ง/ชั่วโมง จนถึง 7 วันหลังวันเริ่มงาน
/// </summary>
public class MagicLinkService
{
    // TODO: IssueAsync / VerifyAsync / CreateSession
}
