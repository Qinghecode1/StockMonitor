using StockMonitor.Api.Entities;

namespace StockMonitor.Api.Adapters;

/// <summary>搜索结果</summary>
public record SearchResult(string Code, string Name, string Secucode, string Market, string MarketName);

/// <summary>公司基本信息</summary>
public record OrgInfo(string Secucode, string? FullName, string? Industry, DateTime? ListingDate, DateTime? FoundDate, long? TotalShares);

/// <summary>分红融资汇总抓取结果</summary>
public record BonusFinancingFetch(
    List<(int Year, double? TotalDividend, int IpoNum, int SeoNum, int AllotmentNum)> Years,
    double? CumulativeFinancing,
    string? FinancingNote);

/// <summary>
/// 数据源适配器接口。东财为默认实现；Tushare/AkShare 等以后可加新实现。
/// 所有方法对网络失败应抛异常，由 DataSyncService 记录到 SyncState。
/// </summary>
public interface IDataSourceAdapter
{
    string Name { get; }

    Task<List<SearchResult>> SearchAsync(string keyword, CancellationToken ct = default);
    Task<OrgInfo?> GetOrgInfoAsync(string secucode, CancellationToken ct = default);
    Task<List<PerformanceRecord>> GetPerformancesAsync(string secucode, CancellationToken ct = default);
    Task<List<BalanceSheet>> GetBalanceSheetsAsync(string secucode, CancellationToken ct = default);
    Task<List<CashFlowRecord>> GetCashFlowsAsync(string secucode, CancellationToken ct = default);
    Task<List<DividendRecord>> GetDividendsAsync(string secucode, CancellationToken ct = default);
    Task<BonusFinancingFetch?> GetBonusFinancingAsync(string secucode, CancellationToken ct = default);
    /// <summary>拉取 [fromDate, today] 的每日估值</summary>
    Task<List<ValuationRecord>> GetValuationHistoryAsync(string secucode, DateTime fromDate, CancellationToken ct = default);
    /// <summary>日K收盘价序列（fq: 0 不复权 / 1 前复权），业绩趋势图叠加股价用</summary>
    Task<List<(DateTime Date, double Close)>> GetDailyKlineAsync(string secucode, DateTime fromDate, int fq = 1, CancellationToken ct = default);
    Task<List<MarketIndexRecord>> GetIndexHistoryAsync(string indexCode, DateTime fromDate, CancellationToken ct = default);
}
