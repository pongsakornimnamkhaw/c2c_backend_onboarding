using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Onboarding.Application.Abstractions;
using Onboarding.Domain.Entities;

namespace Onboarding.Infrastructure.Persistence.Interceptors;

/// <summary>
/// บันทึกการเปลี่ยนค่าของ entity ที่อยู่ใน allowlist ลง audit_logs ในทรานแซกชันเดียวกับข้อมูลหลัก (แก้/ลบ)
/// ส่วนแถวที่เพิ่มใหม่ต้องรอ id จากฐานข้อมูล จึงบันทึกหลัง SaveChanges ด้วยการบันทึกอีกรอบ (ไม่อยู่ในทรานแซกชันเดียวกัน)
///
/// ไม่ audit: MagicLinkToken, InboundEvent, OutboxMessage, AuditLog (ไม่อยู่ใน allowlist)
/// ฟิลด์ที่ไม่เก็บค่าลง before/after แม้ entity อยู่ใน allowlist ระบุไว้ใน <see cref="Audited"/>
/// (PDPA / PDF หน้า 20: ไม่เก็บรหัสผ่าน ลิงก์เข้าใช้ หรือเนื้อหาไฟล์) · action เชิงธุรกิจเขียนผ่าน AuditTrail
/// </summary>
public sealed class AuditLogInterceptor(ICurrentUser currentUser, TimeProvider time) : SaveChangesInterceptor
{
    private static readonly Dictionary<Type, HashSet<string>> Audited = new()
    {
        [typeof(NewHire)] = [nameof(NewHire.NationalIdEncrypted), nameof(NewHire.Phone), nameof(NewHire.PersonalEmail)],
        [typeof(OnboardingPlan)] = [],
        [typeof(PlanTask)] = [],
        [typeof(Document)] = [nameof(Document.StorageKey)],
        [typeof(Handover)] = [],
        [typeof(ProbationEvaluation)] = [],
        [typeof(OnboardingTemplate)] = [],
        [typeof(TemplateTask)] = [],
        [typeof(TemplateTaskRule)] = [],
        [typeof(UserRole)] = [],
        [typeof(Team)] = [],
        [typeof(TeamMember)] = [],
        [typeof(BenefitRule)] = [],
        [typeof(FirstDayInfo)] = [],
        [typeof(FaqEntry)] = [],
    };

    private readonly List<EntityEntry> _pendingAdds = [];

    public static bool IsAudited(Type entityType) => Audited.ContainsKey(entityType);

    // ---------- ก่อนบันทึก ----------
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is { } ctx) CaptureBeforeSave(ctx);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
    {
        if (eventData.Context is { } ctx) CaptureBeforeSave(ctx);
        return ValueTask.FromResult(result);
    }

    // ---------- หลังบันทึก ----------
    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        if (eventData.Context is { } ctx && TakePendingAdds(ctx)) ctx.SaveChanges();
        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken ct = default)
    {
        if (eventData.Context is { } ctx && TakePendingAdds(ctx)) await ctx.SaveChangesAsync(ct);
        return result;
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => _pendingAdds.Clear();

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken ct = default)
    {
        _pendingAdds.Clear();
        return Task.CompletedTask;
    }

    private void CaptureBeforeSave(DbContext ctx)
    {
        _pendingAdds.Clear();

        foreach (var entry in ctx.ChangeTracker.Entries().Where(e => IsAudited(e.Entity.GetType())).ToList())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    _pendingAdds.Add(entry);
                    break;
                case EntityState.Modified:
                    var (before, after) = Diff(entry);
                    ctx.Add(Build("updated", entry, before, after));
                    break;
                case EntityState.Deleted:
                    ctx.Add(Build("deleted", entry, Snapshot(entry, original: true), null));
                    break;
            }
        }
    }

    private bool TakePendingAdds(DbContext ctx)
    {
        if (_pendingAdds.Count == 0) return false;

        foreach (var entry in _pendingAdds)
            ctx.Add(Build("created", entry, null, Snapshot(entry, original: false)));

        _pendingAdds.Clear();
        return true;
    }

    private AuditLog Build(string action, EntityEntry entry, Dictionary<string, object?>? before, Dictionary<string, object?>? after)
        => new()
        {
            ActorEmail = currentUser.ActorEmail,
            Action = action,
            Entity = entry.Metadata.GetTableName() ?? entry.Metadata.ClrType.Name,
            EntityId = KeyOf(entry),
            Before = before is { Count: > 0 } ? JsonSerializer.Serialize(before) : null,
            After = after is { Count: > 0 } ? JsonSerializer.Serialize(after) : null,
            At = time.GetUtcNow(),
        };

    /// <summary>เก็บเฉพาะฟิลด์ที่เปลี่ยนจริงและไม่อยู่ในรายการต้องห้าม</summary>
    private static (Dictionary<string, object?> Before, Dictionary<string, object?> After) Diff(EntityEntry entry)
    {
        var ignored = Audited[entry.Entity.GetType()];
        var before = new Dictionary<string, object?>();
        var after = new Dictionary<string, object?>();

        foreach (var p in entry.Properties.Where(p => p.IsModified && !ignored.Contains(p.Metadata.Name)))
        {
            if (Equals(p.OriginalValue, p.CurrentValue)) continue;
            var key = SnakeCase.From(p.Metadata.Name);
            before[key] = Normalize(p.OriginalValue);
            after[key] = Normalize(p.CurrentValue);
        }
        return (before, after);
    }

    private static Dictionary<string, object?> Snapshot(EntityEntry entry, bool original)
    {
        var ignored = Audited[entry.Entity.GetType()];
        return entry.Properties
            .Where(p => !ignored.Contains(p.Metadata.Name))
            .ToDictionary(p => SnakeCase.From(p.Metadata.Name), p => Normalize(original ? p.OriginalValue : p.CurrentValue));
    }

    /// <summary>enum เขียนเป็นข้อความ snake_case ให้ตรงกับค่าในฐานข้อมูล</summary>
    private static object? Normalize(object? value) => value is Enum e ? SnakeCase.From(e.ToString()) : value;

    private static string KeyOf(EntityEntry entry)
        => string.Join("|", entry.Metadata.FindPrimaryKey()!.Properties
            .Select(p => Convert.ToString(entry.Property(p.Name).CurrentValue, CultureInfo.InvariantCulture)));
}
