# Backend Master Task Breakdown (`c2c_backend_onboarding`)

| รายการ | รายละเอียด |
| :--- | :--- |
| **รูปแบบการทำงาน** | **Layer-by-Layer** (Foundation → Application Services → API Endpoints → Workers → Phase 2 AI) |
| **จำนวนนักพัฒนา** | **2 คน** (`Dev A` และ `Dev B`) แบ่งไฟล์ชัดเจนเพื่อลด Git Merge Conflict |
| **สถานะปัจจุบัน** | Domain (18 ตาราง + 3NF Migration) และ Infrastructure Adapters เสร็จแล้ว (58/58 tests passed) |

---

## ภาพรวมการแบ่ง Track (2 คนขนานกัน)

* **Dev A (Core Plan, Templates, Manpower & Outbox)**: รับผิดชอบโครงสร้างแม่แบบ แผนรายคน การรับ-ส่งข้อมูลกับ Manpower และ Outbox Worker
* **Dev B (Auth, Execution, Probation, Dashboard & Scheduler)**: รับผิดชอบ Auth, งานประจำวันของน้องใหม่/HR/ทีม, การส่งมอบ, ประเมินโปร, Dashboard และ Daily Scheduler

---

## Layer 0 — Foundation & Seed Data (ทำก่อนเริ่ม Layer 1)

| งานย่อย | ผู้รับผิดชอบ | ไฟล์เป้าหมาย | เกณฑ์ผ่าน (DoD) |
| :--- | :---: | :--- | :--- |
| **0.1 Global Error Handling & Audit Context** | `Dev A` | `Api/Middleware/ErrorHandling.cs`, `AuditContext.cs` | คืน RFC 7807 `ProblemDetails`, ไม่หลุด StackTrace, ส่ง `actor_email` เข้า `AuditLogInterceptor` |
| **0.2 API Key Auth & Scope Authorizer** | `Dev A` | `Api/Middleware/ApiKeyAuth.cs`, `Application/Security/ScopeAuthorizer.cs` | ตรวจ `X-Api-Key` ขาเข้า Manpower และตรวจสิทธิ์ `user_roles + scope_id` |
| **0.3 Reference & Dev Seed Data** | `Dev B` | `Infrastructure/Persistence/Seed/Reference/*`, `Seed/Dev/*` | Seed ทีม 6 ฝ่าย + แม่แบบพนักงานประจำ + ข้อมูลเดโม่น้องใหม่ และรัน `dotnet ef database update` บน Docker ผ่าน |

---

## Layer 1 — Application Services (Business Logic + Unit Tests)

> เป้าหมาย: เขียน Business Logic และ Unit Test ให้ครบทุก Service ก่อนเริ่มเปิด HTTP Endpoints

### Track ของ Dev A
| งานย่อย | ไฟล์เป้าหมาย | รายละเอียดหลัก |
| :--- | :--- | :--- |
| **1A.1 Template, Benefit & FirstDay Services** | `Application/Templates/TemplateService.cs`, `BenefitRuleService.cs`, `FirstDayInfoService.cs` | CRUD แม่แบบ (แก้แล้วออก `version + 1`), กฎสวัสดิการ, ข้อมูลวันแรก |
| **1A.2 TaskRuleMatcher** | `Application/Plans/TaskRuleMatcher.cs` | คัดงานตาม `employment_type`, `department`, `position`, `work_location` (null = ไม่จำกัด, หลายแถว = OR) |
| **1A.3 PlanGenerator (Snapshot)** | `Application/Plans/PlanGenerator.cs` | สร้าง `onboarding_plans` + คัดลอก `plan_tasks` (ใช้ `AssigneeType` + `AssigneeTeamId` 3NF), กันซ้ำด้วย `(plan_id, task_code)` |
| **1A.4 PlanRescheduler & Cancellation** | `Application/Plans/PlanRescheduler.cs`, `PlanCancellation.cs` | เลื่อนวันเริ่มงาน (ข้ามงานที่ `due_date_overridden = true`, คืนงาน `ready_for_pickup` เป็น `in_progress`), ยกเลิกแผน + เพิกถอน Magic Link |
| **1A.5 ManpowerEventHandler** | `Application/Integrations/ManpowerEventHandler.cs` | รับ `new_hire.accepted`, `start_date_changed`, `cancelled` แบบ Idempotent ด้วย `inbound_events (event_id)` + เข้ารหัส `national_id` |
| **1A.6 Unit Tests (Track A)** | `tests/Onboarding.UnitTests/Plans/*`, `Integrations/*` | เทส Rule Matching, Snapshot, Reschedule, Cancel, Idempotency (ใช้ `FakeTimeProvider`) |

### Track ของ Dev B
| งานย่อย | ไฟล์เป้าหมาย | รายละเอียดหลัก |
| :--- | :--- | :--- |
| **1B.1 MagicLinkService & SsoAccountLinker** | `Application/Auth/MagicLinkService.cs`, `SsoAccountLinker.cs` | สร้าง/ตรวจ Magic Link (เก็บ SHA-256 Hash), ผูก `company_email` + `authentik_sub` เมื่อ IT เปิดบัญชีให้ |
| **1B.2 DocumentReviewService** | `Application/Documents/DocumentReviewService.cs` | อัปโหลดเอกสารขึ้น Storage (เพิ่มแถวใหม่ไม่ทับของเดิม), HR กด `approved` / `rejected` พร้อมเหตุผล |
| **1B.3 HandoverService** | `Application/Tasks/HandoverService.cs` | ลงนัดรับ (`ready_for_pickup`), รายงานตัว (`checked_in_at`), น้องใหม่ยืนยันรับ (`received`) หรือแจ้งปัญหา (`issue_reported`) |
| **1B.4 ProbationService** | `Application/Probation/ProbationService.cs` | หัวหน้าส่งประเมิน 4 ด้าน (`pass`/`fail`/`extend`), HR ยืนยันผล, ปิดแผน และสร้าง `OutboxMessage` (เคารพ `Manpower:Mode = Disabled`) |
| **1B.5 DashboardQueries & NotificationService** | `Application/Dashboard/DashboardQueries.cs`, `Notifications/NotificationService.cs` | Query ภาพรวม HR Dashboard (แยกคน/งานค้าง/งานติดขัด/กรองตาม Scope) + สร้างอีเมลแจ้งเตือนลง Outbox |
| **1B.6 Unit Tests (Track B)** | `tests/Onboarding.UnitTests/Auth/*`, `Tasks/*`, `Probation/*` | เทส Magic Link หมดอายุ/ถูกเพิกถอน, กฎห้าม IT กดรับแทนพนักงาน, รอบขยายเวลาโปร |

---

## Layer 2 — API Endpoints & Contracts (Minimal APIs + Integration Tests)

> เป้าหมาย: เปิด REST Endpoints ให้ครบทุก Feature พร้อม Validation (`FluentValidation`) และตรวจสิทธิ์ฝั่ง Server

### Track ของ Dev A
| งานย่อย | ไฟล์เป้าหมาย | Endpoints หลัก |
| :--- | :--- | :--- |
| **2A.1 HR Template & Config Endpoints** | `Api/Endpoints/Hr/TemplatesEndpoints.cs` | `GET/POST/PUT /api/hr/templates`, `/benefit-rules`, `/first-day-info` |
| **2A.2 Plans Endpoints** | `Api/Endpoints/PlansEndpoints.cs` | `GET /api/plans/{id}`, `PATCH /reschedule`, `POST /cancel`, `PATCH /buddy` |
| **2A.3 Manpower Inbound Endpoint** | `Api/Endpoints/Integrations/ManpowerEventsEndpoints.cs` | `POST /api/integrations/manpower/events` (ตอบ `202` / `200 duplicate` / `400` / `401` / `409`) |
| **2A.4 Contract Schemas & Integration Tests** | `tests/contracts/*.json`, `tests/Onboarding.IntegrationTests/*` | JSON Schema ของ payload ขาเข้า-ขาออก + Integration Test กับ Testcontainers |

### Track ของ Dev B
| งานย่อย | ไฟล์เป้าหมาย | Endpoints หลัก |
| :--- | :--- | :--- |
| **2B.1 Auth & New Hire Portal Endpoints** | `Api/Endpoints/AuthEndpoints.cs`, `MeEndpoints.cs` | `POST /api/auth/magic-link/*`, `GET /api/me/plan`, `POST /api/me/check-in`, `GET /api/me/benefits` |
| **2B.2 Tasks & Handovers Endpoints** | `Api/Endpoints/TasksEndpoints.cs` | `GET /api/tasks/my-queue`, `POST /{id}/start`, `/complete`, `/skip`, `/handover/schedule`, `/receive`, `/report-issue` |
| **2B.3 Documents Endpoints** | `Api/Endpoints/DocumentsEndpoints.cs` | `POST /api/tasks/{id}/documents`, `GET /api/documents/{id}/download`, `POST /api/documents/{id}/review` |
| **2B.4 Probation & HR Dashboard Endpoints** | `Api/Endpoints/ProbationEndpoints.cs`, `Hr/DashboardEndpoints.cs` | `POST /api/plans/{id}/probation/submit`, `/confirm`, `GET /api/hr/dashboard` |

---

## Layer 3 — Background Workers & End-to-End Verification

| งานย่อย | ผู้รับผิดชอบ | ไฟล์เป้าหมาย | รายละเอียดหลัก |
| :--- | :---: | :--- | :--- |
| **3.1 OutboxDispatcher Worker** | `Dev A` | `Api/Workers/OutboxDispatcher.cs` | รันทุก 1 นาที, Claim ด้วย `OutboxClaim.ClaimBatchAsync` (`FOR UPDATE SKIP LOCKED`), ส่งอีเมล/ผลโปร, Retry Exponential Backoff สูงสุด 10 ครั้ง → `dead` |
| **3.2 DailyScheduler Worker** | `Dev B` | `Api/Workers/DailyScheduler.cs` | รัน 08:00 (Asia/Bangkok), สร้างแจ้งเตือน D-7, D-3, D-1, ตรวจงาน Blocking และแจ้งเตือนประเมินวันที่ 112 พร้อม `DedupeKey` |
| **3.3 Full Integration & Smoke Tests** | `Dev A + Dev B` | `tests/Onboarding.IntegrationTests/*` | ทดสอบ End-to-End ครบ 5 ช่วง (D-14 → Day 119) + ตรวจ `AuditLogInterceptor` ไม่เก็บ PII |

---

## Phase 2 — AI Extension (Text-Only, Zero OCR — ทำหลัง Phase 1 นิ่งแล้ว)

| งานย่อย | ผู้รับผิดชอบ | รายละเอียดหลัก |
| :--- | :---: | :--- |
| **AI-1: Vector Store + Onboarding Buddy (RAG)** | `Dev A` | เปลี่ยน Postgres เป็น `pgvector/pgvector:pg16`, เพิ่มตาราง `knowledge_documents` / `knowledge_chunks`, ต่อ `Microsoft.Extensions.AI` (Ollama Dev / Azure OpenAI Prod) + Tool Calling ดึง `benefit_rules` / `first_day_info` (ไม่มีกฎตอบ *"รอ HR ยืนยัน"*) |
| **AI-2: Slide → Micro-Learning** | `Dev B` | อัปโหลด PDF/สไลด์ 120 หน้า → Worker ย่อยเป็นบทเรียน 4 สัปดาห์ + Quiz 3–5 ข้อ (สถานะ `draft` ให้ HR ตรวจก่อน Publish) |
| **AI-3: Probation Feedback Copilot** | `Dev B` | ดึงประวัติ Onboarding จาก DB + Bullet points ของหัวหน้า → ช่วยเกลาความเห็น 4 ด้าน (Streaming, ห้ามตัดสิน Pass/Fail) |
