namespace StockMonitor.Api.Entities;

/// <summary>主要财务指标（按报告期，来自东财 RPT_F10_FINANCE_MAINFINADATA）</summary>
public class PerformanceRecord
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    /// <summary>报告期，如 2026-09-30</summary>
    public DateTime ReportDate { get; set; }
    /// <summary>年报 / 三季报 / 半年报 / 一季报</summary>
    public string ReportType { get; set; } = "";
    /// <summary>如 2026三季报</summary>
    public string ReportDateName { get; set; } = "";
    public DateTime? NoticeDate { get; set; }

    // —— 业绩趋势 ——
    /// <summary>营业总收入（元）</summary>
    public double? Revenue { get; set; }
    public double? RevenueYoY { get; set; }
    /// <summary>归母净利润（元）</summary>
    public double? NetProfit { get; set; }
    public double? NetProfitYoY { get; set; }
    /// <summary>扣非净利润（元）</summary>
    public double? DeductProfit { get; set; }
    public double? DeductProfitYoY { get; set; }

    // —— 利润质量 ——
    public double? GrossMargin { get; set; }
    public double? NetMargin { get; set; }
    /// <summary>加权 ROE</summary>
    public double? Roe { get; set; }
    public double? RoeDeduct { get; set; }
    public double? DebtRatio { get; set; }
    public double? Roic { get; set; }

    // —— 每股 ——
    public double? Eps { get; set; }
    public double? Bps { get; set; }
    /// <summary>每股经营现金流</summary>
    public double? OcfPerShare { get; set; }

    // —— 单季（东财直出）——
    public double? QRevenueYoY { get; set; }
    public double? QProfitYoY { get; set; }
    public double? QDeductYoY { get; set; }
    public double? QRevenueQoQ { get; set; }
    public double? QProfitQoQ { get; set; }
}
