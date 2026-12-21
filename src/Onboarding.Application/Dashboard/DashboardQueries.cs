namespace Onboarding.Application.Dashboard;

/// <summary>
/// Query ฝั่งอ่านของ HR Dashboard (สเปกหัวข้อ 5) กรองตามขอบเขต user_roles เสมอ:
/// ความพร้อมก่อนเริ่มงาน แยกจากการรับของจริง · งานเลยกำหนดแยกตามทีม · เอกสารรอตรวจ · ประเมินโปรใกล้ครบ ·
/// รายการ outbox ที่ dead · แผน needs_template / needs_review
/// </summary>
public class DashboardQueries
{
    // TODO: GetSummaryAsync(scope, filters)
}
