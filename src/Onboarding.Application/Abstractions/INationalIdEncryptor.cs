namespace Onboarding.Application.Abstractions;

/// <summary>เข้ารหัส/ถอดรหัสเลขบัตรประชาชน (new_hires.national_id_encrypted) — ห้าม log ทั้งก่อนและหลังเข้ารหัส</summary>
public interface INationalIdEncryptor
{
    string Encrypt(string plainText);

    /// <summary>เรียกเฉพาะตอนแสดงให้ HR ที่มีสิทธิ์ในเคสนั้น</summary>
    string Decrypt(string cipherText);
}
