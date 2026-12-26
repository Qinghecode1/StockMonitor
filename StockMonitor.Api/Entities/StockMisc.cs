namespace StockMonitor.Api.Entities;

/// <summary>四部分检查清单条目（公司筛选-01：填不完就不买）</summary>
public class ChecklistItem
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    /// <summary>1=企业基本情况 2=所属行业 3=财务指标 4=股价信息</summary>
    public int Part { get; set; }
    /// <summary>字段键，如 pricing_power</summary>
    public string FieldKey { get; set; } = "";
    public string? FieldValue { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}

/// <summary>持仓记录（成本、数量、买入理由 —— 买卖一致性原则的落点）</summary>
public class Holding
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public DateTime BuyDate { get; set; }
    /// <summary>买入均价（元）</summary>
    public double BuyPrice { get; set; }
    public double Shares { get; set; }
    /// <summary>买入理由（买卖一致性：以什么理由买入，就以该理由是否仍成立决定卖出）</summary>
    public string? Reason { get; set; }
    /// <summary>买入理由状态：成立 / 部分成立 / 不成立</summary>
    public string? ReasonStatus { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? SellDate { get; set; }
    public double? SellPrice { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>每只股票每类数据的同步状态</summary>
public class SyncState
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    /// <summary>org / performance / balance / cashflow / dividend / bonus / valuation</summary>
    public string Kind { get; set; } = "";
    public DateTime? LastSyncAt { get; set; }
    public string? Error { get; set; }
}

/// <summary>应用设置（键值对：数据源选择、Tushare token、阈值覆盖等）</summary>
public class AppSetting
{
    public string Key { get; set; } = "";
    public string? Value { get; set; }
}
