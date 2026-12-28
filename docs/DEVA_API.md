# API และโน้ตส่งมอบของ BE-A (FAQ · แชตบอต · ขอความช่วยเหลือ · ความรู้สึกพนักงาน)

สำหรับทีม Frontend (FE-1, FE-2) และ BE-B · รูปแบบข้อมูลตาม `TEAM_PLAN.md` · สัญญาเต็มดูที่ `GET /openapi/v1.json` (Development)

## ข้อตกลงร่วม

- JSON เป็น `camelCase` · **enum ทุกตัวเป็นข้อความ `snake_case`**
- Error เป็น RFC 7807 `ProblemDetails`: `400` ข้อมูลผิด · `401` ยังไม่ล็อกอิน · `403` ไม่มีสิทธิ์ · `404` ไม่พบข้อมูล · `409` / `422` ผิดกติกาธุรกิจ
- เรียกจาก browser ใช้ `fetch(url, { credentials: "include" })` (ทุกเส้นใต้ `/api/me/*` รองรับ Magic Link session ของพนักงานใหม่ผ่าน `SessionGuard` อยู่แล้ว)

---

## Endpoints (A2 – A6)

| Method + Path | ผู้ใช้ | Request / Response |
|---|---|---|
| `GET /api/hr/faqs` | HR, TemplateAdmin | รายการ `FaqDto[]` (บทบาทอื่นได้ `403`) |
| `POST /api/hr/faqs` | HR, TemplateAdmin | `{ question, answer, keywords, teamId?, isPublished?, isSampleData? }` → `201` |
| `PUT /api/hr/faqs/{id}` | HR, TemplateAdmin | body เดียวกับ POST → `200` (`404` ถ้าไม่พบ) |
| `DELETE /api/hr/faqs/{id}` | HR, TemplateAdmin | `204` (`404` ถ้าไม่พบ) |
| `POST /api/me/assistant/ask` | พนักงานใหม่ | `{ question }` → `{ kind: "answer" \| "unknown", text, source, suggestedTeamId, isSampleData }` |
| `GET /api/me/support-requests` | พนักงานใหม่ | รายการเรื่องขอความช่วยเหลือของตนเอง |
| `POST /api/me/support-requests` | พนักงานใหม่ | `{ teamId, topic, detail }` → `201` (แจ้งเตือนทีมผ่าน `OutboxService`) |
| `GET /api/support-requests?status=` | สมาชิกฝ่าย | รายการเฉพาะของฝ่ายที่สังกัดใน `team_members` (คนนอกฝ่ายได้ `403`) |
| `POST /api/support-requests/{id}/start` | สมาชิกฝ่ายเจ้าของเรื่อง | เปลี่ยน `open` → `in_progress` (ฝ่ายอื่นได้ `403`) |
| `POST /api/support-requests/{id}/resolve` | สมาชิกฝ่ายเจ้าของเรื่อง | `{ note }` (ห้ามว่าง) → `resolved` + แจ้งเตือนพนักงานผ่าน `OutboxService` |
| `GET /api/me/pulse` | พนักงานใหม่ | รายการความรู้สึกที่ส่งแล้วของตนเอง |
| `POST /api/me/pulse` | พนักงานใหม่ | `{ moment, mood, comment?, wantsContact }` → `201` (ส่งซ้ำรอบเดิมไม่ได้) |
| `GET /api/hr/pulse?moment=` | HR ในขอบเขต | รายการความรู้สึกเฉพาะขอบเขต `ScopeId` ของ HR (หัวหน้าและ role อื่นได้ `403`) |

---

## ค่า Enum และรายละเอียดสำหรับ FE-1

- **แชตบอต (`POST /api/me/assistant/ask`)**:
  - `source` ที่คืนได้: `"faq"`, `"faq+my_plan"`, `"my_plan"`, `"benefits"`, `"first_day_info"`, `"faq_ai"`, `"none"`
  - ถ้า `isSampleData === true` ให้ติดป้าย `"ข้อมูลจำลอง"`
  - ถ้า `kind === "unknown"` ให้แสดงปุ่มส่งเรื่องให้ฝ่ายดูแล โดย pre-select ฝ่ายจาก `suggestedTeamId` (หากไม่เป็น `null`)
- **เรื่องขอความช่วยเหลือ (`support_requests`)**:
  - `status`: `"open"`, `"in_progress"`, `"resolved"`
- **ความรู้สึกพนักงาน (`pulse_responses`)**:
  - **`moment` (Enum 5 ค่า)**: `"day1"`, `"day7"`, `"day30"`, `"day45"`, `"day90"` (ส่งค่าอื่นได้ `400`, `mood` ต้องอยู่ช่วง `1–5`)
  - หน้าหัวหน้าห้ามเรียกหรือแสดงข้อมูลความรู้สึก (Backend บล็อก `403` ให้แล้ว)
- **FAQ (`faq_entries`)**:
  - `keywords` คั่นด้วยคอมมาหรือช่องว่าง เช่น `"อีเมล,email,รหัสผ่าน"`
  - แชตบอตจะดึงเฉพาะรายการที่ `isPublished = true` เท่านั้น

---

## โน้ตสำหรับ BE-B (การ Merge และ AI Config)

1. **ลำดับการ Merge PR ของ BE-A (`#13` – `#18`)**:
   - `#13` (`feat/db-bea-schema` — A1) → Merge เข้า `main` ก่อน
   - `#14` (`feat/assistant-faq` — A2), `#16` (`feat/support-requests` — A4), `#17` (`feat/pulse-check` — A5) → เปลี่ยน base เป็น `main` แล้ว Merge ต่อได้ทันที
   - `#15` (`feat/assistant-ask` — A3) → หลัง `#14`
   - `#18` (`feat/assistant-ai` — A6) → หลัง `#15`
2. **Migration (`#12` vs `#13`)**:
   - ทั้ง `#12` (BE-B) และ `#13` (BE-A) มี EF Migration แยกกัน หาก `#12` Merge เข้า `main` ก่อน ให้แจ้ง BE-A เพื่อ rebase `#13` และอัปเดต `OnboardingDbContextModelSnapshot.cs` ให้ไม่ชนกัน
3. **กติกากันชนและข้อมูลอ่อนไหว**:
   - ไม่ได้แก้ `NotificationService.cs`, `DevDataSeeder.cs`, `PermanentTemplate.cs`, `SessionGuard.cs`
   - `SupportRequest` และ `PulseResponse` ไม่ได้อยู่ใน `AuditLogInterceptor.Audited` จึงไม่ถูกบันทึกลง `audit_logs`
4. **ตั้งค่า AI สำหรับ A6 (`appsettings.json` / Environment Variables)**:
   - ค่าเริ่มต้น `Assistant:Ai:Enabled = false` (ปิดไว้ บอตทำงานด้วย A3 keyword + ข้อมูลจริง)
   - เมื่อทีมพร้อมเปิดใช้ AI สามารถตั้งค่า `Assistant:Ai:Enabled = true` พร้อม `BaseUrl`, `ApiKey`, `Model` (รองรับ OpenAI, Gemini OpenAI-compat, Groq, OpenRouter, Ollama)
   - ส่งให้ AI เฉพาะคำถาม + รายการ FAQ (`id`, `question`, `keywords`) ไม่มีข้อมูลพนักงาน และหาก AI ล่ม/timeout จะ fallback กลับ A3 อัตโนมัติ

---

## โน้ตสำหรับ FE-2

- ไม่มีไฟล์หรือสัญญา API ที่ชนกับ BE-A ฝากเปิด export `request` จาก `services/api.ts` ตามแผนช่วง 0 เพื่อให้ FE-1 เชื่อมต่อ API ด้านบนได้ทันที
