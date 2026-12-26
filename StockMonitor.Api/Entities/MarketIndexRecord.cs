namespace StockMonitor.Api.Entities;

/// <summary>指数每日估值（来自中证指数官网，目前用于沪深300 水位）</summary>
public class MarketIndexRecord
{
    public long Id { get; set; }
    /// <summary>指数代码，如 000300</summary>
    public string IndexCode { get; set; } = "";
    public DateTime TradeDate { get; set; }
    public double? Close { get; set; }
    /// <summary>市盈率（滚动）</summary>
    public double? Pe { get; set; }
    /// <summary>股息率（%，如接口提供）</summary>
    public double? DividendYield { get; set; }
}
