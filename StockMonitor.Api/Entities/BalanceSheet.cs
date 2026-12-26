namespace StockMonitor.Api.Entities;

/// <summary>资产负债表关键科目（合并报表，来自东财 RPT_F10_FINANCE_GBALANCE，单位元）</summary>
public class BalanceSheet
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public DateTime ReportDate { get; set; }
    public string ReportType { get; set; } = "";
    public DateTime? NoticeDate { get; set; }
    /// <summary>审计意见（如 标准无保留意见）</summary>
    public string? AuditOpinion { get; set; }

    // 资产端
    /// <summary>货币资金</summary>
    public double? MonetaryFunds { get; set; }
    /// <summary>交易性金融资产（理财等，算"现金+理财"用）</summary>
    public double? TradeFinAsset { get; set; }
    /// <summary>应收票据</summary>
    public double? NoteRece { get; set; }
    /// <summary>应收账款</summary>
    public double? AccountsRece { get; set; }
    public double? Prepayment { get; set; }
    /// <summary>其他应收款</summary>
    public double? OtherRece { get; set; }
    /// <summary>存货</summary>
    public double? Inventory { get; set; }
    public double? TotalCurrentAssets { get; set; }
    public double? FixedAsset { get; set; }
    /// <summary>在建工程</summary>
    public double? Cip { get; set; }
    public double? IntangibleAsset { get; set; }
    public double? Goodwill { get; set; }
    /// <summary>长期待摊费用</summary>
    public double? LongPrepaidExpense { get; set; }
    public double? TotalAssets { get; set; }

    // 负债端
    /// <summary>短期借款</summary>
    public double? ShortLoan { get; set; }
    /// <summary>应付票据</summary>
    public double? NotePayable { get; set; }
    /// <summary>应付账款</summary>
    public double? AccountsPayable { get; set; }
    /// <summary>合同负债（经营性负债，预收性质）</summary>
    public double? ContractLiab { get; set; }
    /// <summary>应付职工薪酬</summary>
    public double? StaffSalaryPayable { get; set; }
    /// <summary>应交税费</summary>
    public double? TaxPayable { get; set; }
    public double? OtherPayable { get; set; }
    /// <summary>一年内到期的非流动负债</summary>
    public double? NoncurrentLiab1Year { get; set; }
    public double? TotalCurrentLiab { get; set; }
    /// <summary>长期借款</summary>
    public double? LongLoan { get; set; }
    /// <summary>应付债券</summary>
    public double? BondPayable { get; set; }
    /// <summary>租赁负债</summary>
    public double? LeaseLiab { get; set; }
    public double? TotalNoncurrentLiab { get; set; }
    public double? TotalLiabilities { get; set; }

    // 权益端
    public double? ShareCapital { get; set; }
    public double? TotalParentEquity { get; set; }
    public double? TotalEquity { get; set; }
}
