using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using Microsoft.Extensions.Options;
using Onboarding.Application.Abstractions;

namespace Onboarding.Infrastructure.Storage;

public class StorageOptions
{
    /// <summary>Dev: "UseDevelopmentStorage=true" หรือสตริงของ Azurite · Production: connection string ของ storage account</summary>
    public string ConnectionString { get; set; } = "";

    public string Container { get; set; } = "onboarding-documents";
}

/// <summary>
/// Azure Blob แบบ private + SAS อายุสั้น — Dev ใช้ Azurite ตัวเดียวกับ Production จึงมี implementation เดียว
/// หมายเหตุ: SAS แบบนี้ต้องใช้ shared key (connection string) ถ้า Production เปลี่ยนไปใช้ Managed Identity
/// ต้องเปลี่ยนเป็น user delegation SAS · ยังรอยืนยันบริการที่บริษัทอนุญาต (คำถามข้อ 1)
/// </summary>
public sealed class AzureBlobDocumentStorage(IOptions<StorageOptions> options, TimeProvider time) : IDocumentStorage
{
    private readonly Lazy<BlobContainerClient> _container = new(() =>
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.ConnectionString))
            throw new InvalidOperationException("ยังไม่ได้ตั้งค่า Storage:ConnectionString");
        return new BlobContainerClient(o.ConnectionString, o.Container);
    });

    public async Task SaveAsync(string storageKey, Stream content, string mime, CancellationToken ct = default)
    {
        await _container.Value.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: ct);
        var blob = _container.Value.GetBlobClient(storageKey);
        await blob.UploadAsync(content, new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = mime },
        }, ct);
    }

    public Task<Uri> CreateDownloadUrlAsync(string storageKey, TimeSpan lifetime, CancellationToken ct = default)
    {
        var blob = _container.Value.GetBlobClient(storageKey);
        if (!blob.CanGenerateSasUri)
            throw new InvalidOperationException("สร้าง SAS ไม่ได้: ต้องใช้ shared key หรือเปลี่ยนเป็น user delegation SAS");

        return Task.FromResult(blob.GenerateSasUri(BlobSasPermissions.Read, time.GetUtcNow().Add(lifetime)));
    }
}
