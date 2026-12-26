namespace StockMonitor.Api.Entities;

/// <summary>分红送配明细（来自东财 RPT_SHAREBONUS_DET）</summary>
public class DividendRecord
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    /// <summary>对应报告期（年报/中报分红归属期）</summary>
    public DateTime? ReportDate { get; set; }
    public DateTime? PlanNoticeDate { get; set; }
    public DateTime? EquityRecordDate { get; set; }
    /// <summary>除权除息日</summary>
    public DateTime? ExDividendDate { get; set; }
    public DateTime? PayCashDate { get; set; }
    /// <summary>进度：实施方案 / 董事会预案 / 不分配 等</summary>
    public string Progress { get; set; } = "";
    /// <summary>方案描述，如 10派256.00元(含税)</summary>
    public string ImplPlan { get; set; } = "";
    /// <summary>每 10 股税前派息（元）</summary>
    public double? PretaxPer10Shares { get; set; }
    public long? TotalShares { get; set; }
    /// <summary>该期 EPS（元）</summary>
    public double? Eps { get; set; }
    /// <summary>每 10 股送转股数（如有，从方案文本解析）</summary>
    public double? BonusPer10Shares { get; set; }
}
