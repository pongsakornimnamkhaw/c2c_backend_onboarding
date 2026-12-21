using System.Globalization;
using System.Text.Json;
using Onboarding.Application.Abstractions;
using Onboarding.Domain.Entities;

namespace Onboarding.Application.Auditing;

/// <summary>
/// บันทึกการกระทำเชิงธุรกิจลง audit_logs เช่น "ยืนยันรับอุปกรณ์" "HR ปรับกำหนดงาน" พร้อมเหตุผล
/// ส่วนการเปลี่ยนค่าของแต่ละ entity ที่ AuditLogInterceptor (Infrastructure) บันทึกอัตโนมัติ
/// ห้ามส่งรหัสผ่าน ลิงก์เข้าใช้ เลขบัตรประชาชน หรือเนื้อหาไฟล์เข้ามาใน before/after
/// </summary>
public class AuditTrail(IOnboardingDbContext db, ICurrentUser user, TimeProvider time)
{
    public void Record(string action, string entity, object entityId, object? before = null, object? after = null)
        => db.AuditLogs.Add(new AuditLog
        {
            ActorEmail = user.ActorEmail,
            Action = action,
            Entity = entity,
            EntityId = Convert.ToString(entityId, CultureInfo.InvariantCulture) ?? "",
            Before = before is null ? null : JsonSerializer.Serialize(before),
            After = after is null ? null : JsonSerializer.Serialize(after),
            At = time.GetUtcNow(),
        });
}
