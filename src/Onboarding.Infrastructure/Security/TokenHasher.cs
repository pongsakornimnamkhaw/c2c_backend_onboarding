using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Onboarding.Application.Abstractions;

namespace Onboarding.Infrastructure.Security;

/// <summary>
/// โทเคนสุ่ม 256 บิต + SHA-256 — เหมาะกับโทเคนสุ่มที่เดาไม่ได้ (ไม่ต้องใช้ salt/KDF แบบรหัสผ่าน)
/// ค้นแถวด้วย hash ผ่าน unique index จึงไม่มีการเทียบสตริงที่รั่วเวลา
/// </summary>
public sealed class TokenHasher : ITokenHasher
{
    public string GenerateToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public string Hash(string token)
    {
        ArgumentException.ThrowIfNullOrEmpty(token);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }
}
