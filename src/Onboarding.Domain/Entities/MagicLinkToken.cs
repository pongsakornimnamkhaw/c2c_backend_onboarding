namespace Onboarding.Domain.Entities;

/// <summary>เก็บเฉพาะ hash ของโทเคน ห้ามเก็บลิงก์เต็ม · used_at = null ไม่ได้แปลว่าใช้ได้เสมอ (ต้องเช็คหมดอายุ/สิทธิ์ด้วย)</summary>
public class MagicLinkToken
{
    public int Id { get; set; }
    public int NewHireId { get; set; }
    public required string TokenHash { get; set; }            // unique
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }

    public NewHire NewHire { get; set; } = null!;
}
