using System.Text.Json;

namespace StockMonitor.Api.Adapters;

/// <summary>JSON 安全取值助手（东财返回里 null 极多）</summary>
public static class J
{
    public static string? Str(JsonElement o, string name)
        => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static double? D(JsonElement o, string name)
    {
        if (!o.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.Number => v.GetDouble(),
            JsonValueKind.String when double.TryParse(v.GetString(), out var d) => d,
            _ => null
        };
    }

    public static long? L(JsonElement o, string name)
    {
        var d = D(o, name);
        return d.HasValue ? (long)Math.Round(d.Value) : null;
    }

    public static int? I(JsonElement o, string name)
    {
        var d = D(o, name);
        return d.HasValue ? (int)Math.Round(d.Value) : null;
    }

    public static DateTime? Dt(JsonElement o, string name)
    {
        var s = Str(o, name);
        if (string.IsNullOrEmpty(s)) return null;
        if (DateTime.TryParse(s, out var dt)) return dt;
        return null;
    }

    /// <summary>解析 "20261215" 格式日期</summary>
    public static DateTime? DtCompact(JsonElement o, string name)
    {
        var s = Str(o, name);
        if (string.IsNullOrEmpty(s) || s.Length != 8) return null;
        if (DateTime.TryParseExact(s, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var dt)) return dt;
        return null;
    }
}
