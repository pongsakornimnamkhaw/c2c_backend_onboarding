namespace Onboarding.Application.Abstractions;

/// <summary>สร้างและ hash โทเคนของ magic link — ฐานข้อมูลเก็บเฉพาะ hash ห้ามเก็บลิงก์เต็ม</summary>
public interface ITokenHasher
{
    /// <summary>โทเคนสุ่ม 256 บิต (base64url) สำหรับใส่ในลิงก์</summary>
    string GenerateToken();

    /// <summary>SHA-256 (hex ตัวพิมพ์เล็ก) ของโทเคน ใช้ค้นแถวใน magic_link_tokens</summary>
    string Hash(string token);
}
