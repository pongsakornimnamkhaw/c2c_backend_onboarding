using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Onboarding.Infrastructure.Persistence;

internal static class SnakeCase
{
    public static string From(string name)
    {
        var sb = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c))
            {
                if (i > 0) sb.Append('_');
                sb.Append(char.ToLowerInvariant(c));
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    public static TEnum ParseEnum<TEnum>(string value) where TEnum : struct, Enum
        => Enum.Parse<TEnum>(value.Replace("_", ""), ignoreCase: true);
}

/// <summary>เก็บ enum เป็นข้อความ snake_case ให้ตรงกับค่าในเอกสาร เช่น ReadyForPickup → ready_for_pickup</summary>
internal sealed class SnakeCaseEnumConverter<TEnum> : ValueConverter<TEnum, string> where TEnum : struct, Enum
{
    public SnakeCaseEnumConverter()
        : base(v => SnakeCase.From(v.ToString()), s => SnakeCase.ParseEnum<TEnum>(s)) { }
}
