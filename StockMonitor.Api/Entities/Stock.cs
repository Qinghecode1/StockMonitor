namespace StockMonitor.Api.Entities;

/// <summary>股池中的股票（股池本体）</summary>
public class Stock
{
    /// <summary>6 位代码，主键，如 600519</summary>
    public string Code { get; set; } = "";
    /// <summary>带后缀代码，如 600519.SH</summary>
    public string Secucode { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>SH / SZ / BJ</summary>
    public string Market { get; set; } = "";
    /// <summary>东财行业，如 食品饮料-饮料-白酒</summary>
    public string? Industry { get; set; }
    /// <summary>方法论三类：红利 / 蓝筹 / 创新 / 未分类</summary>
    public string Category { get; set; } = "未分类";
    /// <summary>自定义标签，JSON 数组字符串</summary>
    public string? Tags { get; set; }
    public string? Note { get; set; }
    public DateTime? ListingDate { get; set; }
    /// <summary>成立日期</summary>
    public DateTime? FoundDate { get; set; }
    public long? TotalShares { get; set; }
    public DateTime AddedAt { get; set; } = DateTime.Now;
    public DateTime? LastSyncAt { get; set; }
}
