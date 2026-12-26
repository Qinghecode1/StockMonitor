namespace StockMonitor.Api.Entities;

/// <summary>历年分红融资汇总（来自东财 F10 BonusFinancing/PageAjax 的 lnfhrz 段）</summary>
public class BonusFinancingYear
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    /// <summary>统计年份</summary>
    public int Year { get; set; }
    /// <summary>当年分红总额（元）</summary>
    public double? TotalDividend { get; set; }
    /// <summary>当年 IPO 次数</summary>
    public int IpoNum { get; set; }
    /// <summary>当年增发次数</summary>
    public int SeoNum { get; set; }
    /// <summary>当年配股次数</summary>
    public int AllotmentNum { get; set; }
}

/// <summary>分红融资汇总（每股一行的缓存）</summary>
public class BonusFinancingSummary
{
    public string Code { get; set; } = "";
    /// <summary>累计分红总额（元，= 历年 TOTAL_DIVIDEND 之和）</summary>
    public double? CumulativeDividend { get; set; }
    /// <summary>累计融资总额（元，= IPO + 增发 + 配股 募资合计）</summary>
    public double? CumulativeFinancing { get; set; }
    /// <summary>累计派现募资比（%，>100 优质）</summary>
    public double? DividendFinancingRatio { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}
