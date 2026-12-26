namespace StockMonitor.Api.Entities;

/// <summary>个股每日估值（来自东财 RPT_VALUEANALYSIS_DET，用于正态分布法估值通道）</summary>
public class ValuationRecord
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public DateTime TradeDate { get; set; }
    /// <summary>收盘价（元）</summary>
    public double? Close { get; set; }
    /// <summary>总市值（元）</summary>
    public double? TotalMarketCap { get; set; }
    /// <summary>市盈率 TTM</summary>
    public double? PeTtm { get; set; }
    /// <summary>市盈率（静态，年报）</summary>
    public double? PeLar { get; set; }
    /// <summary>市净率 MRQ</summary>
    public double? Pb { get; set; }
    /// <summary>市销率 TTM</summary>
    public double? PsTtm { get; set; }
    /// <summary>市现率 TTM（经营现金流）</summary>
    public double? PcfTtm { get; set; }
}
