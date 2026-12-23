# Frontend ↔ Backend Contract & Alignment Guide (`c2c_onboarding`)

เอกสารสรุปกติกา, ชื่อสถานะ, ฟิลด์ข้อมูล และรูปแบบ API Response เพื่อให้ทีม **Frontend** (หน้าพนักงาน, ฝ่ายสนับสนุน, HR) และ **Backend** (`c2c_backend_onboarding`) ทำงานตรงกัน 100% (ตอบกลับเอกสาร `frontend-employee.pdf`)

---

## 1. สถานะงาน (`PlanTaskStatus`) — 7 ค่ามาตรฐาน

ฝั่ง Backend และสเปก v2 ใช้ **7 ค่า (snake_case)** ขอให้ฝั่ง Frontend ปรับจากร่างเดิม (`handed_over`) ให้ตรงกันดังนี้:

| ค่าที่ Frontend ร่างเดิม | ค่ามาตรฐาน Backend (ใช้จริง) | ความหมาย |
| :--- | :--- | :--- |
| `todo` | `todo` | ยังไม่เริ่ม |
| `in_progress` | `in_progress` | ฝ่ายที่รับผิดชอบกำลังดำเนินการ |
| `handed_over` | **`ready_for_pickup`** | ฝ่ายเตรียมของเสร็จและลงวันเวลานัดรับแล้ว *(เฉพาะงาน Handover)* |
| `done` *(สำหรับ handover)* | **`received`** | พนักงานกดยืนยันรับของจริงแล้ว *(จบงาน Handover)* |
| *(ยังไม่มี)* | **`issue_reported`** | พนักงานแจ้งปัญหา/ของไม่ครบ พร้อมเหตุผล (`reason`) |
| `done` *(สำหรับงานทั่วไป)* | `done` | จบงานทั่วไป / งานที่พนักงานทำเอง (`action` / `self`) |
| *(ยังไม่มี)* | **`skipped`** | ข้ามงาน (ได้เฉพาะงานที่ไม่บังคับ หรือเมื่อแผนถูกยกเลิก) |

---

## 2. กติกาการเปลี่ยนสถานะและ Handover (บังคับฝั่ง Server)

```text
งานทั่วไป (action / self):
  todo → in_progress → done

งานส่งมอบ (handover):
  todo → in_progress → ready_for_pickup → received
                                       ↘ issue_reported → in_progress / ready_for_pickup (นัดใหม่)
```

* **ห้ามปิดงาน Handover ด้วยปุ่มจบงานทั่วไป**: ฝ่าย (เช่น IT / ธุรการ) กดได้แค่ `start` (`in_progress`) และ `schedule` (`ready_for_pickup`) เท่านั้น
* **เงื่อนไขก่อนเปลี่ยนเป็น `ready_for_pickup`**: ฝ่ายต้องส่ง `appointmentAt` (วันเวลานัดรับ) และ `pickupLocation` (จุดรับของ) มาด้วยทุกครั้ง
* **เงื่อนไขก่อนพนักงานกด `received` หรือ `issue_reported`**:
  1. ต้องเป็นเจ้าของแผนตัวจริงเท่านั้น (IT / HR กดรับแทนไม่ได้)
  2. พนักงานต้อง **รายงานตัววันแรกแล้ว** (`checkedInAt != null`)
  3. กรณี `issue_reported` ต้องกรอก `reason` (ห้ามว่าง)
* **งานบังคับ (`isMandatory = true`)**: กด `skipped` ไม่ได้ แม้จะเป็น HR (ยกเว้นกรณีทั้งแผนถูกยกเลิก `cancelled`)

---

## 3. ประเภทงาน (`taskKind`) และผู้รับผิดชอบ (`assignee`)

Backend แยกเก็บใน DB ตาม 3NF เป็น `requiresHandover (bool)` + `assigneeType` (`team` | `manager` | `new_hire` | `buddy` | `system`) + `assigneeTeamId` (FK → `teams`) แต่จะ **คำนวณและส่งฟิลด์ `taskKind` ให้ Frontend ใช้งานตรง ๆ** ดังนี้:

| `taskKind` | เงื่อนไขจาก Backend |
| :--- | :--- |
| `handover` | `requiresHandover == true` |
| `self` | `requiresHandover == false` และ `assigneeType == "new_hire"` |
| `action` | อื่น ๆ (`team`, `manager`, `buddy`, `system` ที่ไม่ใช่ handover) |

---

## 4. ประวัติการเปลี่ยนสถานะ (`history[]`)

Backend เก็บประวัติการเปลี่ยนสถานะทุกครั้งไว้ในตาราง `audit_logs` อยู่แล้ว และจะ map ส่งคืนใน API Response ตรงตามโครงสร้างที่ Frontend ร่างไว้:

```json
"history": [
  {
    "at": "2027-02-01T09:10:00+07:00",
    "by": "it.non@company.com",
    "action": "handover_scheduled",
    "note": "นัดรับห้อง IT ชั้น 4 เวลา 10:00"
  }
]
```

---

## 5. ฟิลด์หน้าพนักงาน (`GET /api/me/plan`) — อัปเดตลง DB เรียบร้อยแล้ว

Backend เพิ่มฟิลด์ที่ Frontend ร้องขอครบทุกตัวแล้ว (Migration `AddEmployeePortalFields`):

* **ช่วง 1 ใน 5 (`stage`)** — ใช้ค่ามาตรฐาน `snake_case` 5 ค่า:
  * `pre_boarding` (D-14 เอกสารและสัญญา)
  * `pre_start` (D-7 ช่วงรอและเตรียมความพร้อม)
  * `first_day` (วันแรกและรับอุปกรณ์)
  * `first_month` (เดือนแรก อบรมและสวัสดิการ)
  * `probation` (วันที่ 112–119 ประเมินทดลองงาน)
* **หัวหน้าและพี่เลี้ยง**: `managerEmail`, `managerName`, `buddyEmail`, `buddyName`, `buddyPosition`

### ตัวอย่าง JSON Response (`camelCase`)

```json
{
  "planId": 101,
  "status": "active",
  "checkedInAt": "2027-02-01T08:45:00+07:00",
  "employee": {
    "fullNameTh": "ปาล์ม ใจดี",
    "position": "Frontend Developer",
    "department": "ฝ่ายเทคโนโลยีสารสนเทศ",
    "workLocation": "office",
    "startDate": "2027-02-01"
  },
  "manager": {
    "name": "สมชาย หัวหน้าทีม",
    "email": "somchai@company.com"
  },
  "buddy": {
    "name": "เมย์ พี่เลี้ยง",
    "position": "Senior Frontend Developer",
    "email": "may@company.com"
  },
  "firstDayInfo": {
    "arrivalTime": "08:30",
    "location": "อาคารศุภาลัย ชั้น 12 เคาน์เตอร์ HR",
    "dressCode": "ชุดสุภาพ (Smart Casual)",
    "contactNote": "ติดต่อคุณแพรว HR โทร 02-xxx-xxxx"
  },
  "tasks": [
    {
      "id": 501,
      "taskCode": "IT_NOTEBOOK",
      "title": "รับโน้ตบุ๊กและอุปกรณ์",
      "description": "ตรวจสอบตัวเครื่องและสายชาร์จก่อนยืนยันรับ",
      "stage": "first_day",
      "taskKind": "handover",
      "assigneeType": "team",
      "assigneeTeamCode": "IT",
      "assigneeTeamName": "ฝ่ายเทคโนโลยีสารสนเทศ",
      "isMandatory": true,
      "dueDate": "2027-02-01",
      "status": "ready_for_pickup",
      "handover": {
        "appointmentAt": "2027-02-01T10:00:00+07:00",
        "pickupLocation": "ห้อง IT ชั้น 4",
        "issueNote": null
      },
      "history": []
    }
  ]
}
```

---

## 6. รูปแบบ API Response, Error และกติกา Git ร่วมกัน

* **Success Response**: คืน **Direct JSON (`camelCase`)** ตรง ๆ **ไม่มี** wrapper `{ success, data, error }`
* **Error Response**: คืน **RFC 7807 `ProblemDetails`** (`{ type, title, status, detail, errors }`) พร้อมข้อความภาษาไทยใน `detail` เพื่อให้ Frontend นำไปแสดงแจ้งเตือนได้ทันที:
  * `400` Validation error · `401` Unauthenticated · `403` Forbidden · `404` Not Found · `409` / `422` Business rule violation
* **Line Endings (ตอบประเด็น `npm run lint` หน้า 2)**: แนะนำตกลงใช้ **`LF`** (`* text=auto eol=lf` ใน `.gitattributes`) ร่วมกันทั้ง Frontend และ Backend เพื่อไม่ให้เกิดปัญหา lint พังบน Windows
