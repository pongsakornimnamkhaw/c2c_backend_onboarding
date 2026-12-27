# c2c_backend_onboarding

Backend ของระบบ C2C Onboarding (.NET 10, ASP.NET Core, EF Core, PostgreSQL)
อ้างอิงสเปก `เอกสาร/docs/superpowers/specs/2026-12-20-onboarding-design-v2.md` และ `เอกสาร/โครงสร้างฐานข้อมูล-onboarding.pdf`

## Tech stack

| ชั้น | เทคโนโลยี | เวอร์ชัน |
|---|---|---|
| Runtime / SDK | .NET (ล็อกด้วย `global.json`) | 10.0.1xx (SDK) |
| Web | ASP.NET Core, OpenAPI | 10.0.16 |
| ORM / DB | EF Core + Npgsql, PostgreSQL | 10.0.16 / 10.0.4 / **16 ใน compose (ตัดสินใจ 16 หรือ 17 ภายหลัง ตั้งที่ `POSTGRES_VERSION`)** |
| Validation / Log | FluentValidation, Serilog | 12.2.0 / 10.0.0 |
| ไฟล์ | Azure.Storage.Blobs (Dev ใช้ Azurite) | 12.30.2 |
| อีเมล | MailKit (Dev ใช้ Mailpit) | 5.1.1 |
| SSO | Microsoft.AspNetCore.Authentication.OpenIdConnect กับ Authentik | 10.0.16 / 2026.11.1 |
| ทดสอบ | xUnit, Testcontainers PostgreSQL, `FakeTimeProvider` | 2.9.3 / 4.17.0 / 10.11.1 |

เวอร์ชันของ NuGet ทั้งหมดอยู่ที่ `Directory.Packages.props` ที่เดียว (Central Package Management) เกณฑ์ license: MIT / Apache-2.0 / BSD
หลีกเลี่ยง MediatR, AutoMapper, MassTransit และ FluentAssertions เวอร์ชันใหม่ (เปลี่ยนเป็น license เชิงพาณิชย์) และตรวจ license ล่าสุดก่อนเพิ่มทุกแพ็กเกจ

## เริ่มใช้งาน

```powershell
copy .env.example .env                      # แล้วแก้ POSTGRES_PASSWORD
docker compose up -d                        # PostgreSQL + Azurite + Mailpit

cd src\Onboarding.Api
dotnet user-secrets init
dotnet user-secrets set "Security:NationalIdKey" "<base64 ของ 32 ไบต์>"
dotnet user-secrets set "ConnectionStrings:Onboarding" "Host=localhost;Port=5432;Database=onboarding;Username=onboarding;Password=<ตรงกับ .env>"

cd ..\..
dotnet tool restore
$env:Seed__DevData = "true"                 # ใส่ข้อมูลเดโม่ด้วย (ไม่ตั้ง = เฉพาะข้อมูลอ้างอิง)
dotnet ef database update -p src\Onboarding.Infrastructure -s src\Onboarding.Api
Remove-Item Env:Seed__DevData
dotnet run --project src\Onboarding.Api      # http://localhost:5253/health
```

**Seed** ทำงานตอน migrate และรันซ้ำได้

- ข้อมูลอ้างอิง (`Seed/Reference`): ทีม 6 ฝ่าย และแม่แบบพนักงานประจำ เพิ่มเฉพาะที่ยังไม่มี ไม่ทับค่าที่ HR แก้
- ข้อมูลเดโม่ (`Seed/Dev`): ต้องเปิด `Seed:DevData` เอง ใช้ได้เฉพาะ Development
- Production ต้องใช้ `dotnet ef database update` หรือ migration bundle เพราะ SQL จาก `dotnet ef migrations script` ไม่รวม seed

สร้างกุญแจ: `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))`
กล่องอีเมลทดสอบ: http://localhost:8025

```powershell
dotnet build Onboarding.sln
dotnet test Onboarding.sln                  # เทสต์ seed ใช้ Testcontainers ต้องเปิด Docker
```

## โครงสร้าง

```
c2c_backend_onboarding/
├── src/
│   ├── Onboarding.Domain/               ไม่อ้างอิงอะไรเลย
│   │   ├── Common/                      DomainException
│   │   ├── Entities/                    18 ตารางตาม PDF + กติกาสถานะงานใน PlanTask
│   │   └── Enums/
│   ├── Onboarding.Application/          use case + interface (อ้างอิงแค่ Domain, EF Core, FluentValidation)
│   │   ├── Abstractions/                IOnboardingDbContext, ICurrentUser, IDocumentStorage, IEmailSender,
│   │   │                                IManpowerClient, ITokenHasher, INationalIdEncryptor
│   │   ├── Auth/                        MagicLinkService, SsoAccountLinker, AuthOptions
│   │   ├── Templates/                   TemplateService, BenefitRuleService, FirstDayInfoService
│   │   ├── Plans/                       PlanGenerator, TaskRuleMatcher, DueDateCalculator, PlanRescheduler, PlanCancellation
│   │   ├── Tasks/                       HandoverService
│   │   ├── Documents/                   DocumentReviewService
│   │   ├── Probation/                   ProbationService
│   │   ├── Integrations/                ManpowerEventHandler (idempotent ด้วย event_id)
│   │   ├── Notifications/               NotificationService
│   │   ├── Dashboard/                   DashboardQueries
│   │   ├── Outbox/                      OutboxService (มี dedupe key)
│   │   ├── Auditing/                    AuditTrail (action เชิงธุรกิจ)
│   │   └── Security/                    ScopeAuthorizer (user_roles + scope_id)
│   ├── Onboarding.Infrastructure/       implement interface ของ Application
│   │   ├── Persistence/                 OnboardingDbContext, Interceptors/AuditLogInterceptor, OutboxClaim,
│   │   │                                Migrations/, Seed/Reference (ข้อมูลที่ Production ต้องมี), Seed/Dev (ข้อมูลทดลอง)
│   │   ├── Security/                    NationalIdEncryptor (AES-256-GCM), TokenHasher (SHA-256)
│   │   ├── Storage/                     AzureBlobDocumentStorage (Dev = Azurite)
│   │   ├── Email/                       SmtpEmailSender (MailKit)
│   │   └── Manpower/                    ManpowerClient (Live) · MockManpowerClient (Dev) · NullManpowerClient (Disabled)
│   └── Onboarding.Api/
│       ├── Endpoints/                   Auth, Me, Tasks, Plans, Documents, Probation, Hr/*, Integrations/
│       ├── Workers/                     OutboxDispatcher (ทุก 1 นาที), DailyScheduler (08:00)
│       ├── Middleware/                  ApiKeyAuth, DevAuth (Dev เท่านั้น), ErrorHandling, AuditContext
│       ├── Security/                    HttpCurrentUser
│       └── Program.cs
├── tests/
│   ├── Onboarding.UnitTests/            xUnit + FakeTimeProvider
│   ├── Onboarding.IntegrationTests/     WebApplicationFactory, Testcontainers, Architecture/LayeringTests
│   └── contracts/                       JSON schema ของ payload ทั้งสองทิศทาง (Manpower ↔ Onboarding)
├── global.json · Directory.Build.props · Directory.Packages.props · .editorconfig
├── docker-compose.yml · .env.example · Dockerfile
├── docker-compose.sso.yml · docker/authentik/   Authentik ในเครื่องสำหรับทดสอบ SSO
└── Onboarding.sln
```

## SSO (Authentik)

พนักงานภายในเข้าด้วยบัญชีบริษัท (OIDC authorization code + PKCE) แล้วได้ cookie `onboarding_session` อายุ 8 ชั่วโมง (`Auth:Sso:SessionHours`) สิทธิ์มาจากฐานข้อมูลของเรา โดยจับคู่ด้วยอีเมล (`SsoAccountLinker`) อีเมลที่ไม่ใช่ HR ทีม หัวหน้า Buddy หรือพนักงานใหม่ จะเข้าไม่ได้

ไม่ตั้ง `Auth:Sso:Authority` = ปิด SSO และใช้ DevAuth ได้เหมือนเดิม

### ทดสอบในเครื่อง

1. ใส่ค่าหัวข้อ SSO ใน `.env` ตาม `.env.example` แล้วรัน `docker compose -f docker-compose.sso.yml up -d` ครั้งแรกรอราว 2 นาที
   ไฟล์ `docker/authentik/onboarding.yaml` สร้าง client และผู้ใช้ `hr.demo`, `it.demo`, `somchai`, `palm`, `outsider` ให้เอง รหัสผ่านคือ `SSO_DEMO_PASSWORD`
2. ให้ API รู้จัก client (API ไม่ได้อ่าน `.env` เอง)

   ```powershell
   cd src\Onboarding.Api
   dotnet user-secrets set "Auth:Sso:Authority" "http://localhost:9000/application/o/onboarding/"
   dotnet user-secrets set "Auth:Sso:ClientId" "c2c-onboarding"
   dotnet user-secrets set "Auth:Sso:ClientSecret" "<Auth__Sso__ClientSecret ใน .env>"
   ```
3. รัน frontend ด้วย `NEXT_PUBLIC_DATA_SOURCE=api` และ `NEXT_PUBLIC_AUTH=sso`

`palm` เข้าได้หลัง IT จบงาน "เปิดอีเมลบริษัทและบัญชี SSO" ด้วยอีเมล `palm@example.com` ส่วน `outsider` ต้องเข้าไม่ได้เสมอ

ถ้าเว็บไม่ได้อยู่ที่ `http://localhost:3000` ให้ตั้ง `App:FrontendBaseUrl` และ `Cors:AllowedOrigins:0` ให้ตรง (Authentik ในเครื่องอนุญาตพอร์ต 3000 และ 3100)

### ขอ client จากผู้ดูแล Authentik ของบริษัท

| ค่า | ต้องการ |
|---|---|
| Client type / grant | Confidential / Authorization Code |
| Redirect URI | `https://<โดเมนเว็บ>/api/auth/callback` |
| Post-logout redirect URI | `https://<โดเมนเว็บ>/api/auth/signed-out` |
| Scope | `openid`, `profile`, `email` |
| Invalidation flow | flow ที่จบ session ของ Authentik ด้วย ถ้าต้องการให้ออกจากระบบแล้วต้องใส่รหัสใหม่ |

- โดเมนเป็นของ **frontend** เพราะเบราว์เซอร์เรียก API ผ่าน rewrites ของเว็บ
- ระบบเชื่ออีเมลที่ Authentik ส่งมา จึงต้องไม่ให้ผู้ใช้แก้อีเมลของตัวเองใน Authentik
- เก็บ client secret ใน secret store หรือ environment variable `Auth__Sso__ClientSecret` ห้าม commit

## Worker

| ค่า | ค่าเริ่มต้น | ทำอะไร |
|---|---|---|
| `Workers:OutboxEnabled` | `true` | ส่งรายการใน outbox |
| `Workers:DailySchedulerEnabled` | `true` | 08:00 (Asia/Bangkok) เข้าคิวอีเมลเตือนประจำวัน · สตาร์ตหลัง 08:00 จะรันชดเชยทันที |

## กติกาที่ระบบบังคับไว้

- **ชั้นในไม่รู้จักชั้นนอก** Domain ← Application ← Infrastructure / Api และ interface ทุกตัวที่ Infrastructure implement ต้องประกาศที่ Application (`LayeringTests` ตรวจให้)
- **กติกาสถานะงานอยู่ที่ `PlanTask`** (Start, MarkReadyForPickup, Receive, ReportIssue, Complete, Skip) ห้ามแก้ `Status` ตรง ๆ จาก service
- **DevAuth / Manpower Mock เปิดได้เฉพาะ Development** นอกนั้นแอปไม่ยอมสตาร์ต (`DevAuthGuardTests`)
- **Manpower ขาออกปิดเป็นค่าเริ่มต้น** `Manpower:Mode = Disabled` เก็บผลไว้ (`sync_status = disabled`) และไม่ส่งย้อนหลังเองเมื่อเปิดใช้
- **audit_logs** `AuditLogInterceptor` บันทึกเฉพาะ entity ใน allowlist และข้ามฟิลด์ที่ห้ามเก็บ (เลขบัตร โทรศัพท์ อีเมลส่วนตัว storage key) ไม่บันทึก token / outbox / inbound events
- **รันหลาย instance** dispatcher ต้อง claim ด้วย `OutboxClaim.ClaimBatchAsync` (`FOR UPDATE SKIP LOCKED` + lease) และ scheduler ต้องใส่ `DedupeKey` ทุกรายการ

## ยังไม่ได้ทำ / ต้องตัดสินใจ

- `OutboxClaim` ยังไม่ผ่านการทดสอบกับ PostgreSQL จริง
- Authentik ของบริษัท: ต้องขอ client ตามหัวข้อ [SSO](#sso-authentik) (ในเครื่องทดสอบกับ Authentik ของเราเองแล้ว) · รายละเอียด API และข้อที่ต้องตกลงกันอยู่ใน [docs/DEVB_API.md](docs/DEVB_API.md)
- PostgreSQL 16 หรือ 17 · object storage ของ Production (Azure Blob ยังรอยืนยัน) · บริการส่งอีเมล · สัญญา API กับ Manpower (คำถามข้อ 1–5 ในสเปกหัวข้อ 19)
