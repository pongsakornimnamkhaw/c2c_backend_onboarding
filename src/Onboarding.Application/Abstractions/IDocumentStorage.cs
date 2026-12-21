namespace Onboarding.Application.Abstractions;

/// <summary>พื้นที่เก็บเอกสารส่วนตัว (private) — Infrastructure เป็นผู้ implement (เช่น Azure Blob)</summary>
public interface IDocumentStorage
{
    Task SaveAsync(string storageKey, Stream content, string mime, CancellationToken ct = default);

    /// <summary>signed URL อายุสั้น (สเปก: 5 นาที) — เรียกหลังตรวจสิทธิ์ทุกครั้ง</summary>
    Task<Uri> CreateDownloadUrlAsync(string storageKey, TimeSpan lifetime, CancellationToken ct = default);
}
