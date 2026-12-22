# C2C Onboarding — Conceptual Framework (Backend & System Overview)

| รายการ | รายละเอียด |
| :--- | :--- |
| **ระบบ** | C2C Onboarding (`c2c_backend_onboarding`) |
| **สถาปัตยกรรม** | .NET 10 · ASP.NET Core · EF Core · PostgreSQL · Azure Blob (Azurite) · MailKit (Mailpit) |
| **เอกสารอ้างอิง** | `2026-12-20-onboarding-design-v2.md`, `c2c_backend_onboarding/README.md` |
| **ขอบเขต** | ภาพรวมเชิงแนวคิดของระบบ Backend, การเชื่อมต่อภายนอก, วงจร 119 วัน และกรอบความปลอดภัย |

---

## 1. System Context (ภาพรวมระบบในเครือ C2C HR)

ระบบ Onboarding ทำหน้าที่รับช่วงข้อมูลพนักงานใหม่จาก **Manpower** มาบริหารจัดการตั้งแต่ก่อนเริ่มงานจนถึงวันยืนยันผลทดลองงาน โดย **แยกฐานข้อมูลอิสระ** จาก `spl_c2c_core_business` และไม่ก้าวก่ายกฎการนับอัตรากำลังของ Manpower

```mermaid
%%{init: {'theme': 'neutral'}}%%
flowchart LR
    subgraph Upstream["ระบบต้นทาง (C2C HR)"]
        MP["c2c_backend_manpower\n(เจ้าของอัตรากำลัง)"]
    end

    subgraph Identity["ยืนยันตัวตน"]
        SSO["Authentik SSO\n(พนักงานภายใน / Day 1+)"]
        ML["Magic Link\n(น้องใหม่ก่อนเริ่มงาน)"]
    end

    subgraph Onboarding["ระบบ C2C Onboarding"]
        FE["c2c_frontend_onboarding\n(Next.js 16 + MUI 7)"]
        BE["c2c_backend_onboarding\n(.NET 10 API + Workers)"]
        DB[("PostgreSQL\n18 Tables")]
        BLOB[("Object Storage\nAzure Blob / Azurite")]
        MAIL["Email Gateway\nMailKit / Mailpit"]
    end

    MP -->|"1. Event: new_hire.accepted\n(X-Api-Key, Idempotent)"| BE
    BE -.->|"2. Result: passed / failed / extended\n(Outbox, ค่าเริ่มต้น = Disabled)"| MP
    SSO --> FE
    ML --> FE
    FE --> BE
    BE --> DB
    BE --> BLOB
    BE --> MAIL
```

---

## 2. End-to-End 119-Day Conceptual Flow

กรอบแนวคิดหลักคือการเปลี่ยนกระบวนการที่กระจัดกระจายให้เป็น **แผนรายคน (Plan Snapshot)** ที่สร้างอัตโนมัติจากแม่แบบ (Template + Rules) และควบคุมความคืบหน้าผ่าน State Machine

```mermaid
%%{init: {'theme': 'neutral'}}%%
flowchart TD
    E1["1. รับเหตุการณ์จาก Manpower\n(new_hire.accepted)"] --> E2["2. สร้างแผนรายคน (Snapshot)\nTemplate + TaskRuleMatcher + DueDateCalculator"]
    E2 --> M1["D-14: Pre-boarding\nส่ง Magic Link · น้องใหม่อัปโหลดเอกสาร · HR ตรวจ"]
    M1 --> M2["D-7 / D-3 / D-1: Engagement & Readiness\nแจ้งเตือนอัตโนมัติ · IT/Admin/Payroll/จป. เตรียมงาน"]
    M2 --> M3["Day 1: Check-in & Handover\nรายงานตัว · IT ผูก company_email (SSO) · ยืนยันรับของจริง"]
    M3 --> M4["Month 1: Orientation & Benefits\nChecklist อบรม 4 สัปดาห์ · แสดงสิทธิ์ตาม Benefit Rules"]
    M4 --> M5["Day 112–119: Probation Evaluation\nแจ้งเตือนหัวหน้า · ประเมิน 4 ด้าน · HR ยืนยันผล"]
    M5 -->|"Pass / Fail"| END1["ปิดแผน + บันทึก Outbox\n(ส่งผลเมื่อเปิดการเชื่อมต่อ)"]
    M5 -->|"Extend"| M5
```

### หลักการสำคัญของ Lifecycle
* **แยก Template ออกจาก Plan รายคน**: การแก้ไขแม่แบบในอนาคตจะสร้างเวอร์ชันใหม่ ไม่กระทบแผนที่กำลังดำเนินการอยู่
* **แยกการเตรียมของออกจากการรับจริง**: เจ้าของงาน (เช่น IT) เปลี่ยนสถานะได้สูงสุดแค่ `ready_for_pickup` ส่วนการยืนยัน `received` หรือ `issue_reported` ทำได้โดยตัวน้องใหม่เท่านั้น
* **รองรับการเปลี่ยนแปลงแผน**: หากมีการเลื่อนวันเริ่มงาน (`PlanRescheduler`) ระบบคำนวณวันครบกำหนดใหม่เฉพาะงานที่ไม่ได้ถูกแก้วันเอง (`due_date_overridden = false`) และยกเลิกนัดรับของเดิมอัตโนมัติ

---

## 3. Backend Conceptual Architecture (4-Layer Clean Architecture)

สถาปัตยกรรมฝั่ง Backend บังคับทิศทางการพึ่งพาจากชั้นนอกเข้าหาชั้นใน (`Domain` ไม่อ้างอิงชั้นอื่น) โดยมี `LayeringTests` ตรวจสอบอัตโนมัติ

```mermaid
%%{init: {'theme': 'neutral'}}%%
flowchart TB
    subgraph API["1. Onboarding.Api (Entry Point & Workers)"]
        EP["Minimal API Endpoints\n(Auth, Me, Tasks, Plans, Documents, Probation, Hr, Integrations)"]
        MW["Middleware\n(ApiKeyAuth, DevAuth, ErrorHandling, AuditContext)"]
        WK["Background Workers\n(OutboxDispatcher · DailyScheduler)"]
    end

    subgraph APP["2. Onboarding.Application (Use Cases & Ports)"]
        UC["Services\n(PlanGenerator, HandoverService, DocumentReview, Probation, ManpowerEventHandler)"]
        SEC["ScopeAuthorizer\n(user_roles + scope_id)"]
        ABS["Abstractions (Interfaces)\n(IOnboardingDbContext, IDocumentStorage, IEmailSender, IManpowerClient)"]
    end

    subgraph DOM["3. Onboarding.Domain (Pure Core)"]
        ENT["18 Entities + Enums\n(PlanTask State Machine: Start, MarkReadyForPickup, Receive, ReportIssue, Complete, Skip)"]
    end

    subgraph INF["4. Onboarding.Infrastructure (Adapters)"]
        DBI["OnboardingDbContext\n(EF Core + AuditLogInterceptor + OutboxClaim)"]
        CRYP["Security\n(AES-256-GCM NationalId · SHA-256 Token)"]
        EXT["External Adapters\n(AzureBlob/Azurite · MailKit · ManpowerClient Live/Mock/Null)"]
    end

    API --> APP
    INF --> APP
    APP --> DOM
```

---

## 4. Domain Data Model Grouping (18 Tables)

แบ่งตารางทั้งหมดใน PostgreSQL ออกเป็น 4 กลุ่มตามหน้าที่ เพื่อให้ง่ายต่อการทำความเข้าใจและดูแลรักษา:

| กลุ่มข้อมูล | ตารางในฐานข้อมูล | บทบาทหลัก |
| :--- | :--- | :--- |
| **1. Configuration (HR ตั้งค่า)** | `onboarding_templates`, `template_tasks`, `template_task_rules`, `benefit_rules`, `first_day_info` | แม่แบบตามประเภทการจ้าง กฎคัดงานตามตำแหน่ง/หน่วยงาน/สถานที่ กฎสวัสดิการ และข้อมูลวันแรก |
| **2. Organization & Access** | `user_roles`, `teams`, `team_members` | กำหนดสิทธิ์และขอบเขต (`scope_id`) ของ HR รวมถึงรายชื่อสมาชิกในทีม IT, ธุรการ, เงินเดือน, จป., ฝึกอบรม |
| **3. Execution (รายบุคคล)** | `new_hires`, `onboarding_plans`, `plan_tasks`, `documents`, `handovers`, `probation_evaluations` | ข้อมูลพนักงานใหม่ แผนรายคน งานที่ต้องทำ เอกสารแนบ การส่งมอบอุปกรณ์ และผลประเมิน 4 ด้าน |
| **4. Reliability & Security** | `magic_link_tokens`, `inbound_events`, `outbox_messages`, `audit_logs` | Token แบบ Hash, Idempotency ขาเข้า, Outbox + Retry ขาออก และประวัติการเปลี่ยนแปลงข้อมูล |

---

## 5. Security & Reliability Guardrails (กรอบลดช่องโหว่)

| ด้าน | กลไกที่บังคับใช้ในระบบ |
| :--- | :--- |
| **Authorization** | ตรวจสิทธิ์ฝั่ง Server ทุก Endpoint ผ่าน `ScopeAuthorizer` (`user_roles` + `scope_id`) |
| **Data Privacy (PII)** | เข้ารหัส `national_id` ด้วย **AES-256-GCM** และตั้ง `AuditLogInterceptor` ข้ามฟิลด์อ่อนไหว (เลขบัตร โทรศัพท์ อีเมลส่วนตัว Storage Key) |
| **Token Safety** | `magic_link_tokens` เก็บเฉพาะค่า **SHA-256 Hash** ไม่เก็บ Token ดิบ และเพิกถอนทันทีเมื่อยกเลิกแผน |
| **Dev Isolation** | `DevAuth` และ `MockManpowerClient` เปิดใช้ได้เฉพาะ `Development` (มี `DevAuthGuardTests` ป้องกันหลุดขึ้น Production) |
| **Concurrency & Idempotency** | ขาเข้ากันข้อมูลซ้ำด้วย `inbound_events (event_id)` / ขาออกรันได้หลาย Instance ด้วย `FOR UPDATE SKIP LOCKED` + `DedupeKey` |
| **State Integrity** | ห้ามแก้ `PlanTask.Status` ตรง ๆ ต้องผ่านเมธอดใน Domain Entity เพื่อบังคับกติกาการส่งมอบและงานบังคับ |

---

## 6. Future AI Extension (Phase 2 — Text-Only, Human-in-the-Loop)

ออกแบบให้ต่อยอด AI ได้โดยไม่กระทบ Core Logic และ **ไม่ใช้ OCR กับเอกสารส่วนตัว** เพื่อหลีกเลี่ยงปัญหาลายมือและความเสี่ยงด้าน PDPA:

1. **AI Onboarding Buddy (RAG + Tool Calling)**: ตอบคำถามคู่มือพนักงานและดึง `benefit_rules` / `first_day_info` รายบุคคล (ถ้าไม่มีกฎรองรับให้ตอบ *"รอ HR ยืนยัน"*)
2. **Slide → Micro-Learning**: ย่อยสไลด์อบรมเป็นบทเรียนรายสัปดาห์ (Weeks 1–4) + Quiz สั้น ๆ ให้ HR ตรวจแก้ก่อน Publish
3. **Probation Feedback Copilot**: สรุปประวัติ Onboarding จากฐานข้อมูลและช่วยเกลาความเห็น 4 ด้านให้หัวหน้างาน (ไม่ตัดสิน `pass`/`fail`)
