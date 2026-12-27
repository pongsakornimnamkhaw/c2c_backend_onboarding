namespace Onboarding.Domain.Common;

/// <summary>ผิดกติกาธุรกิจ (เช่น ข้ามงานบังคับ รับของก่อนรายงานตัว) — ชั้น Api แปลงเป็น 422</summary>
public class DomainException(string message) : Exception(message);

/// <summary>ไม่พบข้อมูลที่ร้องขอ — ชั้น Api แปลงเป็น 404</summary>
public sealed class NotFoundException(string message) : DomainException(message);

/// <summary>ไม่มีสิทธิ์เข้าถึงหรืออยู่นอกขอบเขต — ชั้น Api แปลงเป็น 403 โดยไม่เปิดเผยว่า resource มีอยู่หรือไม่</summary>
public sealed class ForbiddenException(string message = "ไม่มีสิทธิ์ดำเนินการนี้") : DomainException(message);

/// <summary>สถานะชนกันหรือลำดับเหตุการณ์ไม่ถูกต้อง — ชั้น Api แปลงเป็น 409</summary>
public sealed class ConflictException(string message) : DomainException(message);
