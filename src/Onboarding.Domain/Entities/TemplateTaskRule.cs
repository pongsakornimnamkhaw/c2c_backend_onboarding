namespace Onboarding.Domain.Entities;

/// <summary>
/// เงื่อนไขเลือกงาน: NULL = ไม่จำกัด · หลายช่องในแถวเดียวต้องตรงทุกช่อง · หลายแถวต่องานตรงอย่างน้อยหนึ่งแถว
/// งานที่ไม่มีแถวเลย = ทุกคนได้รับ
/// </summary>
public class TemplateTaskRule
{
    public int Id { get; set; }
    public int TemplateTaskId { get; set; }
    public string? Department { get; set; }
    public string? Position { get; set; }
    public string? WorkLocation { get; set; }

    public TemplateTask TemplateTask { get; set; } = null!;
}
