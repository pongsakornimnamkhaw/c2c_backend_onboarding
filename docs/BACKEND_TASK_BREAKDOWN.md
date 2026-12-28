# Backend Master Task Breakdown (`c2c_backend_onboarding`)

| รายการ | รายละเอียด |
| :--- | :--- |
| **รูปแบบการทำงาน** | **Layer-by-Layer** (Foundation → Application Services → API Endpoints → Workers → Phase 2 AI) |
| **จำนวนนักพัฒนา** | **2 คน** (`Dev A` และ `Dev B`) แบ่งไฟล์และ Endpoint ชัดเจนเพื่อลด Git Merge Conflict |
| **เอกสารอ้างอิง** | `2026-12-20-onboarding-design-v2.md` (ครบหัวข้อ 1–20), `AGENTS.md`, `docs/FRONTEND_CONTRACT_ALIGNMENT.md` |
| **สถานะปัจจุบัน** | Domain (18 ตาราง + 3NF Migration) และ Infrastructure Adapters เสร็จแล้ว (58/58 tests passed) |

---

## ภาพรวมการแบ่ง Track (2 คนขนานกัน)

* **Dev A (Core Plan, Templates, Teams, Audit/Outbox & Manpower)**: รับผิดชอบโครงสร้างแม่แบบ ทีม/สิทธิ์ แผนรายคน การแก้งานในแผน การรับ-ส่งข้อมูล Manpower, Audit Log, Outbox Retry และ Outbox Worker
* **Dev B (Auth, PDPA, Execution, Documents, Probation, Dashboard & Scheduler)**: รับผิดชอบ Magic Link/SSO, PDPA Consent, งานประจำวันของน้องใหม่/ทีม, เอกสาร (Signed URL), การส่งมอบ, ประเมินโปร, HR Dashboard/NewHires และ Daily Scheduler

---

## Layer 0 — Foundation, Schema Gap & Seed Data (ทำก่อนเริ่ม Layer 1)

| งานย่อย | ผู้รับผิดชอบ | ไฟล์เป้าหมาย | เกณฑ์ผ่าน (DoD) |
| :--- | :---: | :--- | :--- |
| **0.1 Global Error Handling & Audit Context** | `Dev A` | `Api/Middleware/ErrorHandling.cs`, `AuditContext.cs` | คืน RFC 7807 `ProblemDetails` (400/401/403/404/409/422), ไม่หลุด StackTrace, ส่ง `actor_email` เข้า `AuditLogInterceptor` |
| **0.2 API Key Auth & Scope Authorizer** | `Dev A` | `Api/Middleware/ApiKeyAuth.cs`, `Application/Security/ScopeAuthorizer.cs` | ตรวจ `X-Api-Key` ขาเข้า Manpower และตรวจสิทธิ์ `user_roles + scope_id` (ตอบ `403` โดยไม่เปิดเผยว่า resource มีอยู่หรือไม่ — T09) |
| **0.3 PDPA Field + Reference & Dev Seed Data** | `Dev B` | `Domain/Entities/NewHire.cs` (`pdpa_accepted_at` + Migration), `Infrastructure/Persistence/Seed/Reference/*`, `Seed/Dev/*` | เพิ่ม `pdpa_accepted_at` (สเปกข้อ 15), Seed ทีม 6 ฝ่าย + แม่แบบพนักงานประจำ (ตามตารางข้อ 10.4) + ข้อมูลเดโม่ และรัน `dotnet ef database update` บน Docker ผ่าน |

---

## Layer 1 — Application Services (Business Logic + Unit Tests)

> เป้าหมาย: เขียน Business Logic และ Unit Test ให้ครบทุก Service ก่อนเริ่มเปิด HTTP Endpoints (ใช้ `TimeProvider` และ `CultureInfo.InvariantCulture` เสมอ)

### Track ของ Dev A
| งานย่อย | ไฟล์เป้าหมาย | รายละเอียดหลัก |
| :--- | :--- | :--- |
| **1A.1 Template, Benefit, FirstDay & Team Services** | `Application/Templates/TemplateService.cs`, `BenefitRuleService.cs`, `FirstDayInfoService.cs`, `TeamRoleService.cs` | CRUD แม่แบบ (แก้แล้วออก `version + 1`), กฎสวัสดิการ, ข้อมูลวันแรก, จัดการ `teams`, `team_members` และ `user_roles` |
| **1A.2 TaskRuleMatcher** | `Application/Plans/TaskRuleMatcher.cs` | คัดงานตาม `employment_type`, `department`, `position`, `work_location` (null = ไม่จำกัด, แถวเดียว = AND, หลายแถว = OR, ข้อมูลสำคัญขาดหรือกฎขัดกัน → `needs_review` — T01, T02) |
| **1A.3 PlanGenerator & Plan Recovery** | `Application/Plans/PlanGenerator.cs` | สร้าง `onboarding_plans` + Snapshot `plan_tasks` (ใช้ `AssigneeType` + `AssigneeTeamId` 3NF), กันซ้ำด้วย `(plan_id, task_code)`, รองรับ HR กด **สร้างแผนใหม่ / ยืนยันแผน** เมื่อสถานะเป็น `needs_template` หรือ `needs_review` (ข้อ 14) |
| **1A.4 PlanRescheduler, Cancellation & Task Editor** | `Application/Plans/PlanRescheduler.cs`, `PlanCancellation.cs`, `PlanTaskEditor.cs` | เลื่อนวันเริ่มงาน (ข้ามงาน `due_date_overridden = true`, คืนงาน `ready_for_pickup` เป็น `in_progress` — T07), ยกเลิกแผน + เพิกถอน Magic Link (T10), เพิ่ม/แก้/ลบงานเสริมโดยหัวหน้า (`allow_manager_edit = true`) และปรับกำหนด/มอบหมายใหม่โดย HR พร้อมเหตุผล (ห้ามลบ/ข้ามงานบังคับ — T05) |
| **1A.5 ManpowerEventHandler** | `Application/Integrations/ManpowerEventHandler.cs` | รับ `new_hire.accepted`, `start_date_changed`, `cancelled` แบบ Idempotent ด้วย `inbound_events (event_id)`, ตอบ `409` เมื่อลำดับสลับ, เข้ารหัส `national_id` |
| **1A.6 Unit Tests (Track A)** | `tests/Onboarding.UnitTests/Plans/*`, `Integrations/*` | ครอบคลุม **T01, T02, T05, T07, T10** + Idempotency + Out-of-order event (ใช้ `FakeTimeProvider`) |

### Track ของ Dev B
| งานย่อย | ไฟล์เป้าหมาย | รายละเอียดหลัก |
| :--- | :--- | :--- |
| **1B.1 MagicLinkService, PDPA & SsoAccountLinker** | `Application/Auth/MagicLinkService.cs`, `SsoAccountLinker.cs` | โทเคนใช้ครั้งเดียวเก็บ SHA-256 **อายุ 15 นาที**, Session น้องใหม่ **7 วัน**, **Rate limit 3 ครั้ง/ชั่วโมง**, หยุดขอลิงก์ใหม่เมื่อ **เลยวันเริ่มงาน 7 วัน**, บันทึก `pdpa_accepted_at` ตอนเข้าครั้งแรก, ผูก `company_email` + `authentik_sub` |
| **1B.2 DocumentReviewService** | `Application/Documents/DocumentReviewService.cs` | ตรวจไฟล์อัปโหลดเฉพาะ **`pdf`/`jpg`/`png` ไม่เกิน 10 MB** (ตอบ `400` ภาษาไทย), เพิ่มแถวใหม่ไม่ทับของเก่า, ออก **Signed URL อายุ 5 นาที** หลังตรวจสิทธิ์ (T09), HR กด `approved`/`rejected` พร้อมเหตุผล |
| **1B.3 HandoverService & Task Execution** | `Application/Tasks/HandoverService.cs` | เปลี่ยนสถานะผ่านเมธอดของ `PlanTask` เท่านั้น: `start`, `complete` (รองรับรับค่า `company_email` เมื่อ IT จบงานเปิดบัญชี), `ready-for-pickup` (บังคับ `appointmentAt` + `pickupLocation`), `check-in`, `receive` (เฉพาะเจ้าของแผนหลังรายงานตัว, กดซ้ำไม่สร้างซ้ำ — T03, T04), `report-issue` (บังคับ `reason`), map `taskKind` + `history[]` จาก `audit_logs` |
| **1B.4 ProbationService** | `Application/Probation/ProbationService.cs` | หัวหน้าส่งประเมิน 4 ด้าน (`pass`/`fail`/`extend`), HR ยืนยันผล, ปิดแผนเมื่อ `pass`/`fail` (เปิดรอบใหม่เมื่อ `extend`), สร้าง `OutboxMessage` (เคารพ `Manpower:Mode = Disabled` — T06, T08) |
| **1B.5 Dashboard, NewHire Detail & Notifications** | `Application/Dashboard/DashboardQueries.cs`, `Notifications/NotificationService.cs` | Query HR Dashboard (แยกคน/งานค้าง/งานติดขัด/กรองตาม Scope), Query รายละเอียดพนักงาน + ถอดรหัส `national_id` ให้เฉพาะ HR, สร้างอีเมลแจ้งเตือนลง Outbox (รวมกรณีรับข้อมูลช้ากว่าวันเตือน → ส่งสรุปครั้งเดียว) |
| **1B.6 Unit Tests (Track B)** | `tests/Onboarding.UnitTests/Auth/*`, `Tasks/*`, `Documents/*`, `Probation/*` | ครอบคลุม **T03, T04, T06, T08, T09** + Magic Link rate limit/expiry + File validation |

---

## Layer 2 — API Endpoints & Contracts (Minimal APIs + Integration Tests)

> เป้าหมาย: เปิด REST Endpoints ให้ตรงกับสเปกข้อ 11.1 พร้อม Validation (`FluentValidation`), Direct JSON (`camelCase`) และ RFC 7807 `ProblemDetails`

### Track ของ Dev A
| งานย่อย | ไฟล์เป้าหมาย | Endpoints หลัก (ตามสเปกข้อ 11.1) |
| :--- | :--- | :--- |
| **2A.1 HR Config & Teams Endpoints** | `Api/Endpoints/Hr/TemplatesEndpoints.cs`, `Hr/TeamsEndpoints.cs` | `CRUD /api/hr/templates`, `/api/hr/templates/{id}/tasks`, `/api/hr/benefits`, `/api/hr/first-day-info`, `CRUD /api/hr/teams` (+ สมาชิกและสิทธิ์ `user_roles`) |
| **2A.2 Plans & PlanTasks Endpoints** | `Api/Endpoints/PlansEndpoints.cs` | `GET /api/plans/{id}`, `PATCH /api/plans/{id}` (buddy/manager), `POST /api/plans/{id}/tasks`, `PATCH/DELETE /api/plans/{id}/tasks/{taskId}`, `PATCH /api/plans/{id}/reschedule`, `POST /api/plans/{id}/cancel`, `POST /api/plans/{id}/regenerate` (`needs_template`/`needs_review`) |
| **2A.3 HR Audit & Outbox Retry Endpoints** | `Api/Endpoints/Hr/AuditEndpoints.cs`, `Hr/OutboxEndpoints.cs` | `GET /api/hr/audit-logs`, `POST /api/hr/outbox/{id}/retry` (ส่งซ้ำรายการ `dead`) |
| **2A.4 Manpower Inbound & Contract Schemas** | `Api/Endpoints/Integrations/ManpowerEventsEndpoints.cs`, `tests/contracts/*.json` | `POST /api/integrations/manpower/events` (`202` / `200 duplicate` / `400` / `401` / `409`) + JSON Schema ขาเข้า-ขาออก + Integration Tests |

### Track ของ Dev B
| งานย่อย | ไฟล์เป้าหมาย | Endpoints หลัก (ตามสเปกข้อ 11.1) |
| :--- | :--- | :--- |
| **2B.1 Auth & New Hire Portal Endpoints** | `Api/Endpoints/AuthEndpoints.cs`, `MeEndpoints.cs` | `POST /api/auth/magic-link/request`, `POST /api/auth/magic-link/verify`, `POST /api/me/pdpa-accept`, `GET /api/me/plan`, `GET /api/me/benefits`, `POST /api/me/check-in` |
| **2B.2 Tasks & Handovers Endpoints** | `Api/Endpoints/TasksEndpoints.cs` | `GET /api/tasks?scope=mine\|team&status=&dueBefore=`, `POST /api/tasks/{id}/start`, `POST /api/tasks/{id}/complete` (รองรับ `companyEmail`), `POST /api/tasks/{id}/skip`, `POST /api/tasks/{id}/ready-for-pickup`, `POST /api/me/tasks/{id}/receive`, `POST /api/me/tasks/{id}/report-issue` |
| **2B.3 Documents Endpoints** | `Api/Endpoints/DocumentsEndpoints.cs` | `POST /api/me/documents` (multipart `pdf`/`jpg`/`png` ≤ 10 MB), `GET /api/documents/{id}/download-url` (Signed URL 5 นาที), `POST /api/documents/{id}/review` |
| **2B.4 Probation & HR Dashboard Endpoints** | `Api/Endpoints/ProbationEndpoints.cs`, `Hr/DashboardEndpoints.cs` | `POST /api/plans/{id}/probation`, `POST /api/plans/{id}/probation/{evalId}/confirm`, `GET /api/hr/dashboard`, `GET /api/hr/new-hires`, `GET /api/hr/new-hires/{id}` |

---

## Layer 3 — Background Workers & Verification Matrix (`T01`–`T10`)

| งานย่อย | ผู้รับผิดชอบ | ไฟล์เป้าหมาย | รายละเอียดหลัก |
| :--- | :---: | :--- | :--- |
| **3.1 OutboxDispatcher Worker** | `Dev A` | `Api/Workers/OutboxDispatcher.cs` | รันทุก 1 นาที, Claim ด้วย `OutboxClaim.ClaimBatchAsync` (`FOR UPDATE SKIP LOCKED`), ส่งอีเมล/ผลโปร, Retry Exponential Backoff (1, 5, 15, 60 นาที, ทุก 6 ชม., สูงสุด 10 ครั้ง → `dead`) |
| **3.2 DailyScheduler Worker** | `Dev B` | `Api/Workers/DailyScheduler.cs` | รัน 08:00 (Asia/Bangkok) ใส่ `DedupeKey` ทุกรายการ: **(1) Daily Digest 1 อีเมล/คน** (งานครบใน 3 วัน + เลยกำหนด), **(2) ข้อความน้องใหม่** D-14/D-7/D-3/D-1 (+ Late arrival สรุปครั้งเดียว), **(3) ตรวจงาน Blocking** D-7/D-3/D-1 แจ้งเจ้าของ+HR, **(4) เปิดประเมินโปรวันที่ 112** แจ้งหัวหน้า + **แจ้ง HR เมื่อเลยกำหนด** |
| **3.3 Integration & T01–T10 Verification** | `Dev A + Dev B` | `tests/Onboarding.IntegrationTests/*` | ทดสอบกับ Testcontainers PostgreSQL ครบทั้ง 10 กรณีตามสเปกข้อ 16.1 + ตรวจ `AuditLogInterceptor` ไม่เก็บ PII |

### Checklist กรณีทดสอบมาตรฐาน (สเปกข้อ 16.1)
* **Dev A**: `T01` (กฎซ้อนกันได้งานโน้ตบุ๊กครั้งเดียว + PPE + จป.), `T02` (ขาดสถานที่ → `needs_review`), `T05` (ห้ามหัวหน้าลบงานบังคับ แต่แก้งานเสริมได้), `T07` (เลื่อนวันเริ่ม 1→2 ก.พ. เลื่อนเตือน/คืนสถานะนัด), `T10` (ยกเลิกเคสก่อนเริ่มงาน หยุดงาน/เพิกถอนลิงก์)
* **Dev B**: `T03` (ปฏิเสธการรับของก่อนรายงานตัว), `T04` (แจ้งปัญหา → นัดใหม่ → ยืนยันรับซ้ำไม่เกิดรายการซ้ำ), `T06` (1 ก.พ. 2027 ครบ 119 วัน = 30 พ.ค., เตือน = 23 พ.ค.), `T08` (ยืนยันผลตอนปิดส่งไม่ยิงออก / ตอนเปิดส่งซ้ำปลายทางรับครั้งเดียว), `T09` (ปฏิเสธการเข้าถึงเคส/เอกสารนอกขอบเขต)

---

## Phase 2 — AI Extension (Text-Only, Zero OCR — ทำหลัง Phase 1 นิ่งแล้ว)

> งานรอบหลังประชุมศุภาลัย (28 ธ.ค. 2026) อยู่ใน [TEAM_PLAN.md](TEAM_PLAN.md) และใช้แทน AI-1 ในรอบนี้: เริ่มจาก FAQ ที่ HR อนุมัติ ยังไม่ทำ Vector Store

| งานย่อย | ผู้รับผิดชอบ | รายละเอียดหลัก |
| :--- | :---: | :--- |
| **AI-1: Vector Store + Onboarding Buddy (RAG)** | `Dev A` | เปลี่ยน Postgres เป็น `pgvector/pgvector:pg16`, เพิ่มตาราง `knowledge_documents` / `knowledge_chunks`, ต่อ `Microsoft.Extensions.AI` (Ollama Dev / Azure OpenAI Prod) + Tool Calling ดึง `benefit_rules` / `first_day_info` (ไม่มีกฎตอบ *"รอ HR ยืนยัน"*) |
| **AI-2: Slide → Micro-Learning** | `Dev B` | อัปโหลด PDF/สไลด์ 120 หน้า → Worker ย่อยเป็นบทเรียน 4 สัปดาห์ + Quiz 3–5 ข้อ (สถานะ `draft` ให้ HR ตรวจก่อน Publish) |
| **AI-3: Probation Feedback Copilot** | `Dev B` | ดึงประวัติ Onboarding จาก DB + Bullet points ของหัวหน้า → ช่วยเกลาความเห็น 4 ด้าน (Streaming, ห้ามตัดสิน Pass/Fail) |
