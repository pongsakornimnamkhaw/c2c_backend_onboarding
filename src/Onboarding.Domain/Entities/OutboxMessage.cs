using Onboarding.Domain.Enums;

namespace Onboarding.Domain.Entities;

/// <summary>รายการรอส่งออก (อีเมล, ผลทดลองงานไป Manpower) — เขียนในทรานแซกชันเดียวกับข้อมูลหลัก</summary>
public class OutboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();            // ใช้เป็น eventId เมื่อส่งซ้ำ
    public required string Type { get; set; }                 // email | manpower_probation_result
    public required string Payload { get; set; }              // JSON (jsonb)
    public OutboxStatus Status { get; set; } = OutboxStatus.Pending;
    public int Attempts { get; set; }
    public DateTimeOffset? NextRetryAt { get; set; }
    public string? LastError { get; set; }

    /// <summary>กันส่งซ้ำ (unique เมื่อไม่ null) เช่น "d7:{planId}:{yyyy-MM-dd}" — scheduler ใช้ตัดรายการซ้ำของผู้รับ แผน ประเภทข้อความ และรอบกำหนดเดียวกัน</summary>
    public string? DedupeKey { get; set; }

    /// <summary>lease: dispatcher ที่ claim รายการนี้ไว้จะถือจนถึงเวลานี้ — instance อื่นข้ามรายการที่ยัง lock อยู่ (ดู OutboxClaim)</summary>
    public DateTimeOffset? LockedUntil { get; set; }
}

public static class OutboxTypes
{
    public const string Email = "email";
    public const string ManpowerProbationResult = "manpower_probation_result";
}
