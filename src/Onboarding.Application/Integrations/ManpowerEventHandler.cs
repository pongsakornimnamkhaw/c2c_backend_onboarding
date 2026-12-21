namespace Onboarding.Application.Integrations;

/// <summary>
/// รับ event จาก Manpower (new_hire.accepted / start_date_changed / cancelled)
/// idempotent ด้วย inbound_events.event_id · ไม่มี template → ตอบ 202 และสร้างแผน needs_template ·
/// start_date_changed ก่อน accepted → 409 ให้ Manpower retry
/// </summary>
public class ManpowerEventHandler
{
    // TODO: HandleAsync(ManpowerEvent)
}
