namespace Onboarding.Application.Abstractions;

/// <summary>ผู้ใช้ของ request ปัจจุบัน — ใช้ใส่ actor_email ใน audit_logs และตรวจสิทธิ์ · งานเบื้องหลังได้ค่า "system"</summary>
public interface ICurrentUser
{
    /// <summary>อีเมลบริษัทของผู้ใช้ (SSO) หรือ null ถ้ายังไม่ล็อกอิน</summary>
    string? Email { get; }

    bool IsAuthenticated => Email is not null;

    /// <summary>มีค่าเมื่อเป็น session จาก magic link ของน้องใหม่ — ใช้จำกัดสิทธิ์ให้เหลือเฉพาะของตัวเอง</summary>
    int? NewHireSessionId => null;

    /// <summary>ค่าที่ใช้เขียน actor_email: อีเมลผู้ใช้ หรือ "system" เมื่อไม่มีผู้ใช้ (worker)</summary>
    string ActorEmail => Email ?? "system";
}
