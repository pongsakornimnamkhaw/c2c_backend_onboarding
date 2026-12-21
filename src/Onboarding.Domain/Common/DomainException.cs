namespace Onboarding.Domain.Common;

/// <summary>ฝ่าฝืนกฎธุรกิจ เช่น เปลี่ยนสถานะงานข้ามขั้น — ชั้น Api แปลงเป็น 409 (หรือ 400 ถ้าข้อมูลจากผู้ใช้ผิด)</summary>
public class DomainException(string message) : Exception(message);
