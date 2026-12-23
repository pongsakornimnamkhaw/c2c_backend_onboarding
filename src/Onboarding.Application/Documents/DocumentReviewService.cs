using Microsoft.EntityFrameworkCore;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Auditing;
using Onboarding.Application.Auth;
using Onboarding.Application.Common;
using Onboarding.Application.Security;
using Onboarding.Application.Tasks;
using Onboarding.Domain.Common;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.Application.Documents;

public sealed record DownloadLink(Uri Url, DateTimeOffset ExpiresAt);

/// <summary>
/// อัปโหลด (pdf/jpg/png ≤ 10 MB) · HR อนุมัติหรือขอส่งใหม่ · ลิงก์ดาวน์โหลดอายุ 5 นาทีหลังตรวจสิทธิ์ทุกครั้ง
/// ส่งใหม่ = เพิ่มแถวใหม่ในงานเดิม ไม่ทับของเก่า
/// </summary>
public sealed class DocumentReviewService(
    IOnboardingDbContext db,
    ICurrentUser user,
    NewHireIdentity identity,
    ScopeAuthorizer auth,
    AuditTrail audit,
    IDocumentStorage storage,
    TimeProvider time)
{
    public const int MaxBytes = 10 * 1024 * 1024;
    public static readonly TimeSpan DownloadLifetime = TimeSpan.FromMinutes(5);

    private static readonly (string Extension, string Mime, byte[] Signature)[] Allowed =
    [
        (".pdf", "application/pdf", "%PDF"u8.ToArray()),
        (".jpg", "image/jpeg", [0xFF, 0xD8, 0xFF]),
        (".jpeg", "image/jpeg", [0xFF, 0xD8, 0xFF]),
        (".png", "image/png", [0x89, 0x50, 0x4E, 0x47]),
    ];

    public async Task<int> UploadAsync(int taskId, string fileName, Stream content, CancellationToken ct = default)
    {
        var hireId = await identity.RequireAsync(ct);
        var task = await db.PlanTasks
            .Include(t => t.Plan).ThenInclude(p => p.NewHire)
            .FirstOrDefaultAsync(t => t.Id == taskId, ct)
            ?? throw new ForbiddenException();

        if (task.Plan.NewHireId != hireId) throw new ForbiddenException();
        TaskAccess.RequireOpenPlan(task.Plan);
        if (!task.RequiresUpload || task.DocumentType is null)
            throw new DomainException("งานนี้ไม่ได้ให้อัปโหลดเอกสาร");
        if (task.Plan.NewHire.PdpaAcceptedAt is null)
            throw new ConflictException("กรุณายอมรับข้อความยินยอม PDPA ก่อนส่งเอกสาร");
        if (task.Status is PlanTaskStatus.Done or PlanTaskStatus.Skipped)
            throw new ConflictException("งานนี้จบแล้ว ไม่ต้องส่งเอกสารเพิ่ม");

        var bytes = await ReadLimitedAsync(content, ct);
        var name = Path.GetFileName(fileName.Trim());
        var type = Allowed.FirstOrDefault(a =>
            name.EndsWith(a.Extension, StringComparison.OrdinalIgnoreCase) && bytes.AsSpan().StartsWith(a.Signature));
        if (type.Mime is null) throw Invalid.Field("file", "อนุญาตเฉพาะไฟล์ pdf, jpg หรือ png ที่เนื้อหาตรงกับนามสกุล");

        // key ไม่มีข้อมูลส่วนบุคคล
        var key = $"plans/{task.PlanId}/tasks/{task.Id}/{Guid.NewGuid():N}{type.Extension}";
        await storage.SaveAsync(key, new MemoryStream(bytes), type.Mime, ct);

        var document = new Document
        {
            PlanTaskId = task.Id,
            DocType = task.DocumentType,
            StorageKey = key,
            FileName = name.Length > 200 ? name[^200..] : name,
            Mime = type.Mime,
            SizeBytes = bytes.Length,
        };
        db.Documents.Add(document);
        if (task.Status is PlanTaskStatus.Todo or PlanTaskStatus.IssueReported) task.Start();
        audit.Record("document_uploaded", "plan_tasks", task.Id);
        await db.SaveChangesAsync(ct);
        return document.Id;
    }

    public async Task ReviewAsync(int documentId, bool approve, string? reason, CancellationToken ct = default)
    {
        await auth.RequireCanReviewDocumentAsync(documentId, ct);
        if (!approve && string.IsNullOrWhiteSpace(reason))
            throw Invalid.Field("reason", "กรุณาระบุเหตุผลที่ให้ส่งใหม่");

        var document = await db.Documents
            .Include(d => d.PlanTask).ThenInclude(t => t.Plan)
            .FirstOrDefaultAsync(d => d.Id == documentId, ct)
            ?? throw new ForbiddenException();
        var task = document.PlanTask;
        TaskAccess.RequireOpenPlan(task.Plan);

        if (document.Status != DocumentStatus.Uploaded)
            throw new ConflictException("เอกสารนี้ตรวจไปแล้ว");
        if (await db.Documents.AnyAsync(d => d.PlanTaskId == task.Id && d.Id > document.Id, ct))
            throw new ConflictException("มีเอกสารฉบับใหม่กว่าในงานนี้ กรุณาตรวจฉบับล่าสุด");

        document.Status = approve ? DocumentStatus.Approved : DocumentStatus.Rejected;
        document.RejectReason = approve ? null : reason!.Trim();
        document.ReviewedBy = user.ActorEmail;
        document.ReviewedAt = time.GetUtcNow();
        audit.Record(approve ? "document_approved" : "document_rejected", "plan_tasks", task.Id,
            after: new { DocumentId = document.Id, Note = document.RejectReason });

        if (approve && TaskQueries.IsOpen(task.Status))
        {
            if (task.Status != PlanTaskStatus.InProgress) task.Start();
            task.Complete(user.ActorEmail, time.GetUtcNow());
            await PlanClosure.TryCloseAsync(db, task.Plan, ct: ct);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<DownloadLink> CreateDownloadUrlAsync(int documentId, CancellationToken ct = default)
    {
        await auth.RequireCanDownloadDocumentAsync(documentId, ct);
        var document = await db.Documents.AsNoTracking()
            .Where(d => d.Id == documentId)
            .Select(d => new { d.StorageKey, d.PlanTask.Plan.NewHireId })
            .FirstAsync(ct);

        // session magic link ต้องเป็นเจ้าของจริง อีเมลส่วนตัวตรงกันอย่างเดียวไม่พอ
        if (user.NewHireSessionId is { } sessionId && sessionId != document.NewHireId)
            throw new ForbiddenException();

        var url = await storage.CreateDownloadUrlAsync(document.StorageKey, DownloadLifetime, ct);
        return new DownloadLink(url, time.GetUtcNow() + DownloadLifetime);
    }

    private static async Task<byte[]> ReadLimitedAsync(Stream content, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxBytes) throw Invalid.Field("file", "ไฟล์ต้องมีขนาดไม่เกิน 10 MB");
        }
        return buffer.ToArray();
    }
}
