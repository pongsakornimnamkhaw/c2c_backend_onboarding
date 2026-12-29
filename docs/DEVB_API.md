# API ของ Dev B (Auth · งาน · เอกสาร · ประเมินโปร · HR Dashboard)

สำหรับทีม frontend และ Dev A · รูปแบบข้อมูลตาม `FRONTEND_CONTRACT_ALIGNMENT.md` · สัญญาเต็มดูที่ `GET /openapi/v1.json` (Development)

## ข้อตกลงร่วม

- JSON เป็น `camelCase` · **enum ทุกตัวเป็นข้อความ `snake_case`** (มีผลกับ endpoint ของ Dev A ด้วย)
- Error เป็น `ProblemDetails`: `400` ข้อมูลผิด · `401` ยังไม่ล็อกอิน · `403` ไม่มีสิทธิ์ · `409` สถานะไม่พร้อม · `422` ผิดกติกา
- เรียกจาก browser ต้องใช้ `fetch(url, { credentials: "include" })` · origin ต้องอยู่ใน `Cors:AllowedOrigins` (Development มี `http://localhost:3000`)

## การเข้าระบบ

| ผู้ใช้ | วิธี |
|---|---|
| น้องใหม่ | `/welcome?token=…` → `POST /api/auth/magic-link/verify` ได้ cookie `onboarding_session` 7 วัน |
| พนักงานภายใน | เปิด `/api/auth/login` ในเบราว์เซอร์ → Authentik → `/api/auth/callback` ได้ cookie `onboarding_session` 8 ชั่วโมง · ออกด้วย `/api/auth/sso-logout` · เข้าไม่สำเร็จกลับไปที่ `/?sso=failed` หรือ `/?sso=no-access` |
| พนักงานภายใน (Development) | header `X-Dev-User` เมื่อเปิด `DevAuth:Enabled` |

session ของน้องใหม่เรียกได้เฉพาะ `/api/auth/*`, `/api/me/*`, `/api/tasks/{id}/start|complete|block|unblock` (งานของตัวเอง) และ `/api/documents/{id}/download-url`

`history[].by` และ audit ของน้องใหม่ที่เข้าด้วย magic link เป็น `new_hire:{id}` ไม่ใช่อีเมลส่วนตัว

## Endpoints

| Method + path | ผู้ใช้ | Body / query |
|---|---|---|
| `POST /api/auth/magic-link/request` | ทุกคน | `{ email }` → `202` เสมอ |
| `POST /api/auth/magic-link/verify` | ทุกคน | `{ token }` → `{ expiresAt, pdpaAccepted }` |
| `GET /api/auth/me` · `POST /api/auth/logout` | ล็อกอินแล้ว | บทบาท: `hrScopes`, `teams`, `isManager`, `isBuddy`, `newHireId` |
| `POST /api/me/pdpa-accept` | น้องใหม่ | ต้องทำก่อนอัปโหลดเอกสาร |
| `GET /api/me/plan` · `GET /api/me/benefits` | น้องใหม่ | |
| `POST /api/me/check-in` | น้องใหม่ | ต้องรายงานตัวก่อนรับของ · ก่อนวันเริ่มงาน (เวลาไทย) ได้ `409` |
| `POST /api/me/documents` | น้องใหม่ | multipart `taskId`, `file` (pdf/jpg/png ≤ 10 MB) |
| `POST /api/me/tasks/{id}/receive` · `report-issue` | น้องใหม่เจ้าของงาน | `report-issue`: `{ reason }` |
| `GET /api/tasks?scope=mine\|team&status=&dueBefore=` | ผู้รับงาน | |
| `POST /api/tasks/{id}/start` · `complete` · `skip` | ผู้รับงาน | `complete`: `{ companyEmail? }` (ฝ่าย IT) · `skip`: `{ reason? }` |
| `POST /api/tasks/{id}/ready-for-pickup` | ทีมที่รับงาน | `{ appointmentAt, pickupLocation }` |
| `POST /api/tasks/{id}/block` | ผู้รับผิดชอบงาน | `{ reason, waitingOnTeamId? หรือ waitingOnTeamCode? }` → `{ id, status, blocked }` |
| `POST /api/tasks/{id}/unblock` | ผู้รับผิดชอบงาน | |
| `GET /api/documents/{id}/download-url` | เจ้าของ, HR ในขอบเขต | ลิงก์อายุ 5 นาที |
| `POST /api/documents/{id}/review` | HR ในขอบเขต | `{ decision: "approved"\|"rejected", reason? }` |
| `POST /api/plans/{id}/probation` | หัวหน้าของแผน | `{ criteria: [4 × { name, score, comment? }], result, extendDays?, comment? }` · ต้องมีคะแนนครบ ไม่ครบได้ `400` |
| `POST /api/plans/{id}/probation/{evalId}/confirm` | HR ในขอบเขต | |
| `POST /api/plans/{id}/progress-reviews` | หัวหน้าของแผน | `{ checkpoint: "day45"\|"day90", criteria: [4 × { name, score 1–5, evidence }], focus?: [{ criterion, action, helper? }] }` |
| `POST /api/me/progress-reviews` | พนักงานเจ้าของแผน | `{ checkpoint: "day45"\|"day90"\|"final", criteria: [4 × { name, score 1–5, evidence? }] }` |
| `GET /api/me/progress-reviews` | พนักงานเจ้าของแผน | เฉพาะผลประเมินตัวเอง |
| `GET /api/plans/{id}/progress` | หัวหน้าของแผน, HR ในขอบเขต | `[{ checkpoint, reviewer: "manager"\|"self", criteria, focus, submittedBy, submittedAt }]` |
| `GET /api/hr/dashboard` · `new-hires` · `new-hires/{id}` | HR (กรองตามขอบเขต) | `readiness`: `ready` · `preparing` · `needs_attention` |

`GET /api/hr/new-hires` ให้ `tasks[] { title, teamCode, teamName, dueDate, done }` ต่อคน ใช้แทน `src/mocks/hr.ts` ได้

ทุก API ที่คืนงาน (`/api/tasks`, `/api/me/plan`, `/api/plans/{id}`, `/api/hr/new-hires`) มีเพิ่ม `blocked: { reason, waitingOnTeamName, at } | null` และ `contact: { name, note } | null`

- ส่งผลประเมินรอบเดิมซ้ำไม่ได้ (`409`)
- หัวหน้าเห็นผลประเมินตัวเองของพนักงานเฉพาะรอบที่ส่งของตัวเองแล้ว
- รายการ `final` ของหัวหน้าใน `progress` มาจากผลประเมินทดลองงาน (`evidence` = `comment`)
- งานติดที่ยังไม่จบทำให้พนักงานคนนั้นเป็น `needs_attention`

## อีเมลอัตโนมัติ (`DailyScheduler` 08:00 Asia/Bangkok)

น้องใหม่ D-14/7/3/1 · งานขวางวันแรกที่ยังไม่พร้อม D-7/3/1 · สรุปงานรายวันต่อผู้รับ · เตือนประเมินทดลองงาน · งานติดหรือเกินกำหนดถึง HR และหัวหน้า (วันละ 1 ฉบับต่อคน) · ก่อนรอบประเมิน 7 วัน (หัวหน้า: รอบ 45/90 · พนักงาน: ประเมินตัวเองทุกรอบ)
ทุกรายการมี `dedupe_key` จึงรีสตาร์ตหรือรันหลาย instance ได้โดยไม่ส่งซ้ำ

## สิ่งที่เกี่ยวกับงาน Dev A

- ผู้รับงานประเภทหัวหน้า/Buddy/น้องใหม่ อ่านจาก **แผนปัจจุบัน** (`managerEmail`, `buddyEmail`) ไม่ใช่ `plan_tasks.assignee_email` ที่คัดลอกตอนสร้างแผน
- `Manpower:Mode = Disabled` → Dev B **ไม่สร้างรายการ outbox** (`sync_status = disabled`) เพราะ `OutboxDispatcher` จะเก็บรายการค้างไว้ส่งเมื่อเปิดใช้ ซึ่งขัดสเปกข้อ 9.2
- `OutboxDispatcher` ยังไม่อัปเดต `probation_evaluations.sync_status` หลังส่ง · HR detail คำนวณสถานะจาก outbox (`dedupe_key = probation:{evaluationId}`)
- เพิ่ม `ICurrentUser.NewHireSessionId` และ `IManpowerClient.IsEnabled` (มีค่าเริ่มต้น ของเดิมไม่ต้องแก้)
- `ErrorHandling` แปลง `BadHttpRequestException` เป็น `400` (เดิมเป็น `500`)
- `PlanGenerator` ไม่คัดลอกอีเมลส่วนตัวลง `plan_tasks.assignee_email` แล้ว (เดิมถูกบันทึกลง audit_logs)
- `POST /api/integrations/manpower/events` รับ enum เป็นข้อความได้หลังตั้ง JSON converter (`employmentType: "permanent"`)
- **ควรแก้:** ถ้า Manpower ไม่ส่ง `scopeId` แผนจะได้ `scope_id = work_location` (`office`/`site`) ซึ่งไม่ตรงกับขอบเขต HR (`HQ`, `SITE-A`) ทำให้ HR มองไม่เห็นแผน ต้องตกลงกติกาแปลงค่า
- การอ่าน `/api/hr/teams|templates|benefits|first-day-info` ต้องเป็น HR หรือ TEMPLATE_ADMIN และ `/api/hr/roles` ต้องเป็น TEMPLATE_ADMIN (เดิมเรียกได้โดยไม่ล็อกอิน)
- **ยังขาด:** magic link ขอได้ถึง 7 วันหลังเริ่มงาน หลังจากนั้นน้องใหม่ต้องเข้าด้วย SSO (IT ต้องกรอก `companyEmail` แล้ว)
