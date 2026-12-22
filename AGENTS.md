# AGENTS.md — C2C Onboarding Backend Coding Rules

กฎมาตรฐานสำหรับ AI และนักพัฒนา Backend ทั้ง 2 คน (`Dev A` / `Dev B`) ใน `c2c_backend_onboarding` เพื่อให้โค้ดออกมาเป็นสไตล์เดียวกัน Merge รวมกันได้โดยไม่ชนกัน และปลอดภัย

---

## 1. Core Principles & Ask-Host-First Rule (บังคับใช้สูงสุด)

1. **ทำให้ง่ายที่สุด แต่มีประสิทธิภาพ ใช้งานได้จริง ลดความซ้ำซ้อน (KISS + DRY)**
   * เขียนโค้ดให้ตรงไปตรงมา อ่านรู้เรื่องในรอบเดียว ห้าม over-engineer
   * **ห้าม**สร้าง Repository Wrapper ซ้อน `IOnboardingDbContext` (ใช้ EF Core `DbSet<T>` ตรง ๆ ใน Application Service)
   * **ห้าม**สร้าง Interface ที่มี Implementation เดียวและไม่ได้ข้ามขอบเขต Infrastructure (Interface มีไว้สำหรับ Port ข้าม Layer ใน `Onboarding.Application/Abstractions/` เท่านั้น)
   * **ห้าม**สร้าง Helper/Base Class ที่ถูกใช้แค่ที่เดียว — ดึงเป็น Shared Helper เมื่อมีการใช้ซ้ำจริงตั้งแต่ 2 จุดขึ้นไปเท่านั้น
2. **ไม่ชัดเจนให้ถาม Host ก่อนเท่านั้น (Ask Host First)**
   * หากเจอ **Requirement ที่ไม่ชัด, Business Rule ที่ขัดกัน, ชื่อฟิลด์ API ที่ยังไม่ตกลง, หรือ Edge Case ที่ไม่ได้ระบุในสเปก** ให้ **หยุดและถาม Host ทันที**
   * **ห้าม**เดาเอง **ห้าม**เติมฟีเจอร์นอก Scope และ **ห้าม**แก้ Schema/Contract โดยไม่ได้รับการยืนยันจาก Host

---

## 2. Scope & License Boundaries

* **ขอบเขตงาน**: แก้ไขเฉพาะใน `c2c_backend_onboarding` เท่านั้น **ห้ามแตะ** `c2c_frontend_onboarding` และ **ห้ามแตะ** `spl_c2c_core_business`
* **NuGet License**: เพิ่มได้เฉพาะแพ็กเกจที่เป็น **MIT / Apache-2.0 / BSD** และต้องระบุเวอร์ชันใน `Directory.Packages.props` ที่เดียวเท่านั้น
* **ห้ามใช้แพ็กเกจเชิงพาณิชย์**: ห้ามเพิ่ม MediatR, AutoMapper, MassTransit, Hangfire Pro หรือ FluentAssertions v8+

---

## 3. Architecture & Domain Integrity

* **ทิศทางการอ้างอิง**: `Domain ← Application ← Infrastructure / Api` (ตรวจอัตโนมัติด้วย `LayeringTests`)
  * `Domain`: ห้ามอ้างอิงโปรเจกต์หรือแพ็กเกจภายนอก
  * `Application`: อ้างอิงได้เฉพาะ `Domain`, `EF Core`, `FluentValidation` และใช้ Port จาก `Abstractions/`
  * `Infrastructure`: Implement Interface ที่ประกาศใน `Application/Abstractions/` เท่านั้น
* **ห้ามแก้ `PlanTask.Status` ตรง ๆ**: ต้องเปลี่ยนสถานะผ่านเมธอดใน `PlanTask` (`Start`, `MarkReadyForPickup`, `Receive`, `ReportIssue`, `Complete`, `Skip`, `ReturnToInProgressForReschedule`, `SkipBecausePlanCancelled`) เท่านั้น
* **3NF Integrity**: ใช้ `AssigneeType` + `AssigneeTeamId` (FK → `teams.id`) ห้ามกลับไปใช้ string ลอย ๆ และยึด `OnboardingPlan.ManagerEmail` เป็นจุดเดียว (ไม่มีใน `NewHire`)
* **Authorization**: ทุก Protected Endpoint ต้องตรวจสิทธิ์ผ่าน `ScopeAuthorizer` ฝั่ง Server เสมอ ห้ามเชื่อค่าจาก Client

---

## 4. Naming Conventions

| รายการ | มาตรฐาน | ตัวอย่างที่ถูกต้อง |
| :--- | :--- | :--- |
| **C# Class / Method / Property** | `PascalCase` | `PlanGenerator`, `GenerateAsync`, `AssigneeTeamId` |
| **Async Method** | ลงท้าย `Async` + รับ `CancellationToken ct = default` เสมอ | `Task<PlanDto> GetByIdAsync(int id, CancellationToken ct = default)` |
| **Application Service** | `<Domain>Service.cs` หรือชื่อตามหน้าที่ชัดเจน | `HandoverService.cs`, `PlanGenerator.cs`, `TaskRuleMatcher.cs` |
| **DTO / Request / Response** | `sealed record` ลงท้าย `Request` / `Response` / `Dto` (วางในไฟล์เดียวกับ Feature หรือ `<Feature>Dtos.cs`) | `ScheduleHandoverRequest`, `PlanSummaryDto` |
| **FluentValidation** | `<RequestName>Validator.cs` | `ScheduleHandoverRequestValidator` |
| **Minimal API Endpoints** | `<Feature>Endpoints.cs` + `Map<Feature>Endpoints(this IEndpointRouteBuilder app)` | `PlansEndpoints.cs` → `MapPlansEndpoints` |
| **REST Route** | `kebab-case` ใต้ `/api/...` | `/api/hr/benefit-rules`, `/api/tasks/{id}/report-issue` |
| **JSON Property** | `camelCase` (ค่าเริ่มต้น ASP.NET Core) | `manpowerEmployeeId`, `assigneeTeamId` |
| **Database Table / Column / Enum** | `snake_case` (แปลงอัตโนมัติใน `OnboardingDbContext`) | `plan_tasks`, `assignee_team_id`, `ready_for_pickup` |
| **Unit / Integration Test** | `Method_condition_expectedResult` (ใช้ underscore ได้) | `Receive_beforeCheckIn_throwsDomainException` |

---

## 5. C# (.NET 10) & EF Core Standards

* **Style**: ใช้ File-scoped namespace, Primary Constructor สำหรับ DI, Collection Expression (`[]`), `required` properties และปฏิบัติตาม `.editorconfig`
* **เวลาและ Locale**:
  * **ห้ามใช้** `DateTime.Now` / `DateTimeOffset.UtcNow` ตรง ๆ → ใช้ `TimeProvider` เสมอ (เพื่อให้ทดสอบด้วย `FakeTimeProvider` ได้)
  * เมื่อ Parse วันที่หรือตัวเลข ISO ต้องส่ง `CultureInfo.InvariantCulture` เสมอ (กันบั๊กปี พ.ศ. บน Windows ภาษาไทย)
* **EF Core Performance & Transactions**:
  * Query อ่านอย่างเดียวต้องใช้ `.AsNoTracking()` และ `.Select(...)` โปรเจกต์เฉพาะฟิลด์ที่ต้องใช้ (ห้าม `.Include(...)` ทั้งกราฟโดยไม่จำเป็น)
  * ใช้ `SaveChangesAsync(ct)` **ครั้งเดียวต่อ 1 Use Case** โดยเฉพาะเมื่อเขียนข้อมูลหลักร่วมกับ `OutboxService.EnqueueAsync(...)` เพื่อให้ลงใน Transaction เดียวกัน
* **ภาษา**:
  * ชื่อตัวแปร, คลาส, เมธอด, ไฟล์ และ Commit Message → **ภาษาอังกฤษ**
  * คอมเมนต์อธิบาย Business Rule และข้อความ Error ที่ส่งให้ผู้ใช้ → **ภาษาไทย** (ตรงตามโค้ดเดิมใน Repo)

---

## 6. API & Error Contract

* **Success Response**: คืน **Direct JSON (`camelCase`)** ตรง ๆ ตาม DTO/List **ห้าม**ห่อ Wrapper `{ success, data, error }`
* **Error Response**: ใช้ **RFC 7807 `ProblemDetails`** ผ่าน `Middleware/ErrorHandling.cs` เท่านั้น (ห้ามส่ง StackTrace ออกไป):
  * `ValidationException` / Input ผิด → `400 Bad Request` (`ValidationProblem`)
  * Unauthenticated / Invalid `X-Api-Key` → `401 Unauthorized`
  * ไม่มีสิทธิ์ / นอก Scope → `403 Forbidden`
  * ไม่พบข้อมูล → `404 Not Found`
  * `DomainException` (ผิดกติกาธุรกิจ / ลำดับ Event สลับ / สถานะชนกัน) → `409 Conflict` หรือ `422 Unprocessable Entity` ตามกรณี

---

## 7. Security & PII Guardrails

* **ห้าม Log ข้อมูลส่วนบุคคล (PII)**: ห้ามเขียน `national_id`, `phone`, `personal_email`, `storage_key`, หรือ Magic Link Token ดิบลง Log หรือ `AuditLog`
* **Encryption & Hashing**: `national_id` ต้องผ่าน `INationalIdEncryptor` (AES-256-GCM) · Magic Link Token ต้องเก็บเฉพาะ `ITokenHasher` (SHA-256)
* **Dev Safety**: ห้ามแก้หรือปิด `DevAuthGuardTests` — `DevAuth` และ `MockManpowerClient` ต้องเปิดได้เฉพาะ `Development` เท่านั้น
* **Multi-Instance Workers**: `OutboxDispatcher` ต้องใช้ `OutboxClaim.ClaimBatchAsync` (`FOR UPDATE SKIP LOCKED`) และ `DailyScheduler` ต้องใส่ `DedupeKey` ทุกรายการ

---

## 8. Git & 2-Developer Merge Workflow

* **Branching**: ห้าม push ตรงเข้า `main` — แตก branch จาก `main` ด้วยรูปแบบ `feat/<scope>-<task>` หรือ `fix/<scope>-<task>` (เช่น `feat/plans-generator`, `feat/tasks-handover`)
* **Conventional Commits** (ภาษาอังกฤษ): `feat(scope): ...`, `fix(scope): ...`, `refactor(scope): ...`, `test(scope): ...`, `chore(scope): ...`
* **ลด Conflict ในไฟล์ร่วม (`Program.cs`, `DependencyInjection.cs`, `OnboardingDbContext.cs`)**:
  * ลงทะเบียน Service ใน `DependencyInjection.cs` และ Map Endpoint ใน `Program.cs` โดย **เรียงตามตัวอักษร A–Z**
  * ห้ามสร้าง EF Core Migration พร้อมกัน 2 คน — ให้ตกลงกันและ `git pull origin main` ก่อนรัน `dotnet ef migrations add` เสมอ และตรวจไฟล์ Migration ทุกครั้งก่อน commit (ระวัง EF เดา `RenameColumn` ผิด)
* **Pre-PR Checklist (ต้องผ่านก่อนเปิด PR ทุกครั้ง)**:
  ```powershell
  $env:CI = "true"
  dotnet build Onboarding.sln --no-incremental
  dotnet test Onboarding.sln
  ```
  ต้องผ่าน **0 Warnings, 0 Errors และ Test ผ่าน 100%**
