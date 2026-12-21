using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Domain.Entities;

namespace Onboarding.Application.Outbox;

/// <summary>
/// ใส่รายการลง outbox_messages — ผู้เรียกต้อง SaveChanges ในทรานแซกชันเดียวกับข้อมูลหลัก
/// (เช่น HR ยืนยันผลทดลองงาน + สร้างรายการส่ง Manpower พร้อมกัน)
/// </summary>
public class OutboxService(IOnboardingDbContext db, TimeProvider time)
{
    /// <param name="dedupeKey">ถ้ามีรายการคีย์เดียวกันอยู่แล้วจะไม่เพิ่มซ้ำ (scheduler รันซ้ำหลัง restart หรือหลาย instance)</param>
    /// <returns>true = เพิ่มแล้ว, false = มีอยู่แล้ว</returns>
    public async Task<bool> EnqueueAsync(string type, string payloadJson, string? dedupeKey = null, CancellationToken ct = default)
    {
        if (dedupeKey is not null && await db.OutboxMessages.AnyAsync(m => m.DedupeKey == dedupeKey, ct))
            return false;

        db.OutboxMessages.Add(new OutboxMessage
        {
            Type = type,
            Payload = payloadJson,
            DedupeKey = dedupeKey,
            NextRetryAt = time.GetUtcNow(),
        });
        return true;
    }
}
