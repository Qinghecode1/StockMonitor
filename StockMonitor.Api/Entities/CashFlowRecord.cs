namespace StockMonitor.Api.Entities;

/// <summary>现金流量表关键项（合并报表，来自东财 RPT_F10_FINANCE_GCASHFLOW，单位元）</summary>
public class CashFlowRecord
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public DateTime ReportDate { get; set; }
    public string ReportType { get; set; } = "";
    public DateTime? NoticeDate { get; set; }
    /// <summary>经营活动产生的现金流量净额</summary>
    public double? NetCashOperate { get; set; }
    /// <summary>购建固定资产、无形资产和其他长期资产支付的现金（资本支出 CapEx）</summary>
    public double? Capex { get; set; }
    /// <summary>投资活动现金流净额</summary>
    public double? NetCashInvest { get; set; }
    /// <summary>筹资活动现金流净额</summary>
    public double? NetCashFinance { get; set; }
    /// <summary>销售商品、提供劳务收到的现金</summary>
    public double? SalesServices { get; set; }
    /// <summary>分配股利、利润或偿付利息支付的现金</summary>
    public double? DividendPaid { get; set; }
}
