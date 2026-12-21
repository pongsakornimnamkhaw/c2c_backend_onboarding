using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Onboarding.Application.Abstractions;

namespace Onboarding.Infrastructure.Security;

public class SecurityOptions
{
    /// <summary>กุญแจ AES-256 เป็น base64 ของ 32 ไบต์ — เก็บใน secret store / user-secrets ห้าม commit</summary>
    public string NationalIdKey { get; set; } = "";
}

/// <summary>
/// AES-256-GCM · รูปแบบข้อมูล: base64(nonce 12 ไบต์ | tag 16 ไบต์ | ciphertext) · nonce สุ่มใหม่ทุกครั้ง
/// ค้นหาด้วยเลขบัตรไม่ได้ (ตั้งใจ) ถ้าต้องค้นให้เพิ่มคอลัมน์ HMAC แยกในอนาคต
/// </summary>
public sealed class NationalIdEncryptor : INationalIdEncryptor
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly byte[] _key;

    public NationalIdEncryptor(IOptions<SecurityOptions> options)
    {
        var raw = options.Value.NationalIdKey;
        if (string.IsNullOrWhiteSpace(raw))
            throw new InvalidOperationException("ยังไม่ได้ตั้งค่า Security:NationalIdKey (base64 ของ 32 ไบต์)");

        try { _key = Convert.FromBase64String(raw); }
        catch (FormatException ex) { throw new InvalidOperationException("Security:NationalIdKey ไม่ใช่ base64", ex); }

        if (_key.Length != 32)
            throw new InvalidOperationException("Security:NationalIdKey ต้องยาว 32 ไบต์ (AES-256)");
    }

    public string Encrypt(string plainText)
    {
        ArgumentException.ThrowIfNullOrEmpty(plainText);
        var plain = Encoding.UTF8.GetBytes(plainText);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];

        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plain, cipher, tag);

        return Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    public string Decrypt(string cipherText)
    {
        ArgumentException.ThrowIfNullOrEmpty(cipherText);
        var data = Convert.FromBase64String(cipherText);
        if (data.Length < NonceSize + TagSize)
            throw new CryptographicException("ข้อมูลเข้ารหัสไม่ถูกต้อง");

        var nonce = data.AsSpan(0, NonceSize);
        var tag = data.AsSpan(NonceSize, TagSize);
        var cipher = data.AsSpan(NonceSize + TagSize);
        var plain = new byte[cipher.Length];

        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(nonce, cipher, tag, plain);

        return Encoding.UTF8.GetString(plain);
    }
}
