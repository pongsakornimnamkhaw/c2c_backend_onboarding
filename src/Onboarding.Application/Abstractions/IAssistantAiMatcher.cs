namespace Onboarding.Application.Abstractions;

/// <summary>รายการ FAQ ที่ส่งให้ AI ช่วยเลือกเท่านั้น — ไม่มีข้อมูลส่วนตัวของพนักงาน (TEAM_PLAN.md ข้อ 9)</summary>
public sealed record FaqCandidate(int Id, string Question, string Keywords);

/// <summary>Port สำหรับให้ AI ช่วยเลือก faqId ที่ตรงกับคำถามจากคลัง FAQ ที่ HR อนุมัติแล้ว (ห้ามแต่งคำตอบเอง)</summary>
public interface IAssistantAiMatcher
{
    /// <returns>faqId ที่ตรงกับคำถาม หรือ null หากปิด AI / ไม่พบรายการที่ตรง / เรียกไม่สำเร็จ (เพื่อ fallback กลับ A3)</returns>
    Task<int?> PickFaqIdAsync(string question, IReadOnlyList<FaqCandidate> faqs, CancellationToken ct = default);
}
