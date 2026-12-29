using Onboarding.Domain.Common;
using Onboarding.Domain.Enums;

namespace Onboarding.Domain.Entities;

/// <summary>งานจริงรายคน — คัดลอก (snapshot) จาก template_tasks ตอนสร้างแผน</summary>
public class PlanTask
{
    public int Id { get; set; }
    public int PlanId { get; set; }
    public int? SourceTemplateTaskId { get; set; }            // null = งานที่เพิ่มเอง
    public required string TaskCode { get; set; }             // unique ต่อแผน (PlanId, TaskCode)
    public required string Title { get; set; }
    public string? Description { get; set; }
    public OnboardingStage Stage { get; set; } = OnboardingStage.PreBoarding;
    public string? Category { get; set; }
    public AssigneeType AssigneeType { get; set; }
    public int? AssigneeTeamId { get; set; }                  // FK → teams.id (บังคับมีค่าเมื่อ AssigneeType = Team)
    public string? AssigneeEmail { get; set; }
    public int OffsetDays { get; set; }
    public DateOnly DueDate { get; set; }
    public bool DueDateOverridden { get; set; }               // true = ห้ามคำนวณใหม่เมื่อเลื่อนวันเริ่มงาน
    public bool IsMandatory { get; set; }
    public bool IsBlocking { get; set; }
    public bool AllowManagerEdit { get; set; }
    public bool RequiresHandover { get; set; }
    public bool RequiresUpload { get; set; }
    public string? DocumentType { get; set; }
    public PlanTaskStatus Status { get; set; } = PlanTaskStatus.Todo;
    public string? CompletedBy { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? Note { get; set; }
    public string? BlockedReason { get; set; }                // งานติดเก็บแยกจาก Status · ว่าง = ไม่ติด
    public int? BlockedWaitingTeamId { get; set; }            // FK → teams.id ฝ่ายที่รออยู่ (ไม่บังคับ)
    public DateTimeOffset? BlockedAt { get; set; }

    public OnboardingPlan Plan { get; set; } = null!;
    public TemplateTask? SourceTemplateTask { get; set; }
    public Team? AssigneeTeam { get; set; }
    public Team? BlockedWaitingTeam { get; set; }
    public List<Document> Documents { get; set; } = [];
    public Handover? Handover { get; set; }

    // ---------- กติกาเปลี่ยนสถานะ (สเปกหัวข้อ 10.2) ----------
    // งานทั่วไป: todo → in_progress → done
    // งานส่งมอบ: todo → in_progress → ready_for_pickup → received | issue_reported
    //            issue_reported → (ทีมแก้แล้วลงนัดใหม่) ready_for_pickup
    // ใช้ method เหล่านี้เท่านั้นเพื่อเปลี่ยน Status — ผู้เรียกต้องตรวจสิทธิ์/ความเป็นเจ้าของงานเองก่อน

    /// <summary>เริ่มทำงาน (หรือกลับมาทำต่อหลังมีการแจ้งปัญหา)</summary>
    public void Start()
    {
        Require(Status is PlanTaskStatus.Todo or PlanTaskStatus.IssueReported, "เริ่มงานได้เฉพาะงานที่ยังไม่เริ่มหรือมีการแจ้งปัญหา");
        Status = PlanTaskStatus.InProgress;
    }

    /// <summary>เตรียมอุปกรณ์เสร็จและลงนัดแล้ว (ผู้เรียกต้องบันทึกวันเวลาและจุดรับใน Handover ก่อน)</summary>
    public void MarkReadyForPickup()
    {
        RequireHandover();
        Require(Status is PlanTaskStatus.InProgress or PlanTaskStatus.IssueReported, "ลงนัดรับได้เฉพาะงานที่กำลังดำเนินการหรือมีการแจ้งปัญหา");
        Status = PlanTaskStatus.ReadyForPickup;
    }

    /// <summary>พนักงานยืนยันรับของ (เฉพาะของตนเองและหลังรายงานตัว — ตรวจที่ HandoverService)</summary>
    public void Receive(string receivedBy, DateTimeOffset at)
    {
        RequireHandover();
        Require(Status == PlanTaskStatus.ReadyForPickup, "ยืนยันรับได้เมื่อทีมลงนัดรับแล้วเท่านั้น");
        Status = PlanTaskStatus.Received;
        ClearBlock();
        CompletedBy = receivedBy;
        CompletedAt = at;
    }

    /// <summary>พนักงานแจ้งปัญหา (เช่น ขาดสายชาร์จ) — ต้องมีเหตุผล</summary>
    public void ReportIssue(string reason)
    {
        RequireHandover();
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Require(Status == PlanTaskStatus.ReadyForPickup, "แจ้งปัญหาได้เมื่อทีมลงนัดรับแล้วเท่านั้น");
        Status = PlanTaskStatus.IssueReported;
    }

    /// <summary>จบงานทั่วไป — ห้ามใช้แทนการรับของ</summary>
    public void Complete(string completedBy, DateTimeOffset at)
    {
        Require(!RequiresHandover, "งานส่งมอบต้องให้พนักงานยืนยันรับ ใช้ปุ่มจบงานไม่ได้");
        Require(Status == PlanTaskStatus.InProgress, "จบงานได้เฉพาะงานที่กำลังดำเนินการ");
        Status = PlanTaskStatus.Done;
        ClearBlock();
        CompletedBy = completedBy;
        CompletedAt = at;
    }

    /// <summary>ข้ามงาน — งานบังคับข้ามไม่ได้ (แม้เป็น HR)</summary>
    public void Skip()
    {
        Require(!IsMandatory, "งานบังคับข้ามไม่ได้");
        Require(Status is not (PlanTaskStatus.Done or PlanTaskStatus.Received or PlanTaskStatus.Skipped), "งานนี้จบหรือถูกข้ามไปแล้ว");
        Status = PlanTaskStatus.Skipped;
        ClearBlock();
    }

    /// <summary>แจ้งว่างานติด — ได้ทุกงานที่ยังไม่จบ ต้องมีเหตุผล สถานะงานไม่เปลี่ยน</summary>
    public void Block(string reason, Team? waitingOn, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Require(!IsClosed, "งานนี้จบหรือถูกข้ามไปแล้ว แจ้งว่าติดไม่ได้");
        Require(BlockedAt is null, "งานนี้แจ้งว่าติดไว้แล้ว");
        BlockedReason = reason.Trim();
        BlockedWaitingTeam = waitingOn;
        BlockedWaitingTeamId = waitingOn?.Id;
        BlockedAt = at;
    }

    /// <summary>ปลดสถานะติด · จบหรือข้ามงานก็ปลดให้เอง</summary>
    public void Unblock() => ClearBlock();

    /// <summary>เลื่อนวันเริ่มงานหลังลงนัดไว้แล้ว: ยกเลิกนัดเดิมและคืนเป็นกำลังดำเนินการจนกว่าจะลงนัดใหม่ (สเปกหัวข้อ 10.4)</summary>
    public void ReturnToInProgressForReschedule()
    {
        if (Status == PlanTaskStatus.ReadyForPickup) Status = PlanTaskStatus.InProgress;
    }

    /// <summary>ทั้งแผนถูกยกเลิกก่อนเริ่มงาน: งานค้างเป็น skipped ได้แม้เป็นงานบังคับ (สเปกหัวข้อ 10.4)</summary>
    public void SkipBecausePlanCancelled()
    {
        if (IsClosed) return;
        Status = PlanTaskStatus.Skipped;
        ClearBlock();
    }

    private bool IsClosed => Status is PlanTaskStatus.Done or PlanTaskStatus.Received or PlanTaskStatus.Skipped;

    private void ClearBlock()
    {
        BlockedReason = null;
        BlockedWaitingTeam = null;
        BlockedWaitingTeamId = null;
        BlockedAt = null;
    }

    private void RequireHandover() => Require(RequiresHandover, "งานนี้ไม่ใช่งานส่งมอบ");

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new DomainException(message);
    }
}
