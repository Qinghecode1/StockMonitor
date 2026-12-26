using StockMonitor.Api.Entities;

namespace StockMonitor.Api.Adapters;

/// <summary>
/// Tushare Pro 适配器（预留桩）。在设置里填入 token 后可启用：
///   POST https://api.tushare.pro  body: { api_name, token, params, fields }
/// 需要实现的接口映射：daily_basic（估值）、income/balancesheet/cashflow（三表）、dividend（分红）等。
/// 高频调用需要积分，个人使用建议继续以东财为主。
/// </summary>
public class TushareAdapter : IDataSourceAdapter
{
    public string Name => "tushare";

    private readonly string? _token;
    public TushareAdapter(string? token) { _token = token; }

    private static Task<T> NotReady<T>() where T : class?
        => Task.FromResult<T>(null!);

    public Task<List<SearchResult>> SearchAsync(string keyword, CancellationToken ct = default) => NotReady<List<SearchResult>>();
    public Task<OrgInfo?> GetOrgInfoAsync(string secucode, CancellationToken ct = default) => NotReady<OrgInfo?>();
    public Task<List<PerformanceRecord>> GetPerformancesAsync(string secucode, CancellationToken ct = default) => NotReady<List<PerformanceRecord>>();
    public Task<List<BalanceSheet>> GetBalanceSheetsAsync(string secucode, CancellationToken ct = default) => NotReady<List<BalanceSheet>>();
    public Task<List<CashFlowRecord>> GetCashFlowsAsync(string secucode, CancellationToken ct = default) => NotReady<List<CashFlowRecord>>();
    public Task<List<DividendRecord>> GetDividendsAsync(string secucode, CancellationToken ct = default) => NotReady<List<DividendRecord>>();
    public Task<BonusFinancingFetch?> GetBonusFinancingAsync(string secucode, CancellationToken ct = default) => NotReady<BonusFinancingFetch?>();
    public Task<List<ValuationRecord>> GetValuationHistoryAsync(string secucode, DateTime fromDate, CancellationToken ct = default) => NotReady<List<ValuationRecord>>();
    public Task<List<(DateTime Date, double Close)>> GetDailyKlineAsync(string secucode, DateTime fromDate, int fq = 1, CancellationToken ct = default) => NotReady<List<(DateTime, double)>>();
    public Task<List<MarketIndexRecord>> GetIndexHistoryAsync(string indexCode, DateTime fromDate, CancellationToken ct = default) => NotReady<List<MarketIndexRecord>>();
}
