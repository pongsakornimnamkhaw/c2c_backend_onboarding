using Microsoft.EntityFrameworkCore;
using Onboarding.Domain.Entities;

namespace Onboarding.Infrastructure.Persistence;

/// <summary>
/// "จอง" รายการ outbox ที่ถึงเวลาส่งให้ dispatcher ตัวเดียว: UPDATE ... RETURNING ใน statement เดียว
/// ใช้ FOR UPDATE SKIP LOCKED จึงไม่ชนกันเมื่อรันหลาย instance และใช้ lease (locked_until)
/// เพื่อให้รายการที่ instance เดิมค้างกลางทางถูกหยิบใหม่เมื่อ lease หมด
/// ผู้เรียกส่งเสร็จแล้วต้องอัปเดต status/attempts/next_retry_at และเคลียร์ locked_until
/// </summary>
public static class OutboxClaim
{
    public static Task<List<OutboxMessage>> ClaimBatchAsync(
        OnboardingDbContext db, int batchSize, TimeSpan lease, TimeProvider time, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        var until = now.Add(lease);

        return db.OutboxMessages
            .FromSql($"""
                UPDATE outbox_messages SET locked_until = {until}
                WHERE id IN (
                    SELECT id FROM outbox_messages
                    WHERE status = 'pending'
                      AND (next_retry_at IS NULL OR next_retry_at <= {now})
                      AND (locked_until IS NULL OR locked_until < {now})
                    ORDER BY next_retry_at NULLS FIRST
                    LIMIT {batchSize}
                    FOR UPDATE SKIP LOCKED)
                RETURNING *
                """)
            .ToListAsync(ct);
    }
}
