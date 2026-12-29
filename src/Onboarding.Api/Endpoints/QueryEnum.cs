using System.Text.Json;
using Onboarding.Application.Common;

namespace Onboarding.Api.Endpoints;

/// <summary>อ่าน enum จาก query string ด้วยรูป snake_case เดียวกับใน JSON · ไม่ส่งมา = null · ค่าอื่น = 400</summary>
public static class QueryEnum
{
    public static T? Parse<T>(string field, string? value) where T : struct, Enum
    {
        if (string.IsNullOrEmpty(value)) return null;
        foreach (var item in Enum.GetValues<T>())
            if (string.Equals(JsonNamingPolicy.SnakeCaseLower.ConvertName(item.ToString()), value, StringComparison.OrdinalIgnoreCase))
                return item;
        throw Invalid.Field(field, "ค่าที่ส่งมาไม่ถูกต้อง");
    }
}
