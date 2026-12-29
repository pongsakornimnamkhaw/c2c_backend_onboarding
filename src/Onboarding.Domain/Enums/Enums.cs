namespace Onboarding.Domain.Enums;

public enum EmploymentType { Permanent, Contract, Daily, Intern }

/// <summary>สถานะของแผน (onboarding_plans.status)</summary>
public enum PlanStatus { NeedsTemplate, NeedsReview, Active, Completed, Cancelled }

/// <summary>สถานะงาน (plan_tasks.status) — ตั้งชื่อ PlanTaskStatus เพื่อไม่ชนกับ System.Threading.Tasks.TaskStatus</summary>
public enum PlanTaskStatus { Todo, InProgress, ReadyForPickup, Received, IssueReported, Done, Skipped }

public enum DocumentStatus { Uploaded, Approved, Rejected }

public enum OutboxStatus { Pending, Sent, Dead }

/// <summary>ผลที่หัวหน้าเสนอ</summary>
public enum ProbationResult { Pass, Fail, Extend }

/// <summary>รอบประเมินระหว่างทดลองงาน (progress_reviews.checkpoint)</summary>
public enum ReviewCheckpoint { Day45, Day90, Final }

/// <summary>ใครเป็นผู้ประเมินในรอบนั้น</summary>
public enum ReviewerType { Manager, Self }

/// <summary>สถานะการส่งผลทดลองงานกลับไป Manpower</summary>
public enum ProbationSyncStatus { Disabled, Pending, Sent, Failed }

/// <summary>ประเภทผู้รับผิดชอบงาน (ใช้ร่วมกับ assignee_team_id เมื่อเป็น Team)</summary>
public enum AssigneeType { Team, Manager, NewHire, Buddy, System }

/// <summary>ช่วง 1 ใน 5 ของแผน Onboarding (D-14, D-7, วันแรก, เดือนแรก, ทดลองงาน)</summary>
public enum OnboardingStage { PreBoarding, PreStart, FirstDay, FirstMonth, Probation }

/// <summary>สถานะเรื่องขอความช่วยเหลือที่พนักงานส่งให้ฝ่ายสนับสนุน (support_requests.status)</summary>
public enum SupportRequestStatus { Open, InProgress, Resolved }

/// <summary>ช่วงเวลาเก็บความรู้สึกพนักงานระหว่าง Onboarding (pulse_responses.moment)</summary>
public enum PulseMoment { Day1, Day7, Day30, Day45, Day90 }
