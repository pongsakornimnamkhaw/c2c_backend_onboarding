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

/// <summary>สถานะการส่งผลทดลองงานกลับไป Manpower</summary>
public enum ProbationSyncStatus { Disabled, Pending, Sent, Failed }
