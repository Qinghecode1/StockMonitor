using Microsoft.EntityFrameworkCore;
using StockMonitor.Api.Adapters;
using StockMonitor.Api.Data;
using StockMonitor.Api.Entities;

namespace StockMonitor.Api.Services;

/// <summary>同步结果</summary>
public record SyncResult(bool Ok, string Code, List<string> Messages, List<string> Errors);

/// <summary>
/// 数据同步服务：按股票拉取全部数据集并落库（增量/全量自动判断）。
/// 数据集：org（公司概况）、performance（主要指标）、balance（资产负债）、cashflow（现金流）、
/// dividend（分红明细）、bonus（分红融资汇总）、valuation（每日估值，增量追新）。
/// </summary>
public class DataSyncService
{
    private readonly AppDbContext _db;
    private readonly IDataSourceAdapter _adapter;

    /// <summary>每日估值最长回补窗口（年），兼顾 8 年与 12 年窗口算法（前复权日K拉取也按此口径）</summary>
    public const int ValuationYears = 12;

    public DataSyncService(AppDbContext db, IDataSourceAdapter adapter)
    {
        _db = db;
        _adapter = adapter;
    }

    public async Task<SyncResult> SyncStockAsync(string code, bool force = false, CancellationToken ct = default)
    {
        var stock = await _db.Stocks.FindAsync(new object[] { code }, ct)
            ?? throw new InvalidOperationException($"股票 {code} 不在股池中");
        var messages = new List<string>();
        var errors = new List<string>();

        await SyncKindAsync(code, force, "org", async () =>
        {
            var info = await _adapter.GetOrgInfoAsync(stock.Secucode, ct);
            if (info != null)
            {
                if (!string.IsNullOrEmpty(info.FullName)) messages.Add($"公司全称: {info.FullName}");
                stock.Industry = info.Industry ?? stock.Industry;
                stock.ListingDate = info.ListingDate ?? stock.ListingDate;
                stock.FoundDate = info.FoundDate ?? stock.FoundDate;
            }
        }, errors, ct);

        await SyncKindAsync(code, force, "performance", async () =>
        {
            var rows = await _adapter.GetPerformancesAsync(stock.Secucode, ct);
            if (rows.Count == 0) throw new InvalidOperationException("主要指标返回为空");
            await ReplaceRangeAsync(_db.Performances.Where(x => x.Code == code), rows);
            messages.Add($"业绩指标 {rows.Count} 期");
        }, errors, ct);

        await SyncKindAsync(code, force, "balance", async () =>
        {
            var rows = await _adapter.GetBalanceSheetsAsync(stock.Secucode, ct);
            if (rows.Count == 0) throw new InvalidOperationException("资产负债表返回为空");
            await ReplaceRangeAsync(_db.BalanceSheets.Where(x => x.Code == code), rows);
            messages.Add($"资产负债表 {rows.Count} 期");
        }, errors, ct);

        await SyncKindAsync(code, force, "cashflow", async () =>
        {
            var rows = await _adapter.GetCashFlowsAsync(stock.Secucode, ct);
            if (rows.Count == 0) throw new InvalidOperationException("现金流量表返回为空");
            await ReplaceRangeAsync(_db.CashFlows.Where(x => x.Code == code), rows);
            messages.Add($"现金流量表 {rows.Count} 期");
        }, errors, ct);

        await SyncKindAsync(code, force, "dividend", async () =>
        {
            var rows = await _adapter.GetDividendsAsync(stock.Secucode, ct);
            await ReplaceRangeAsync(_db.Dividends.Where(x => x.Code == code), rows);
            messages.Add($"分红记录 {rows.Count} 条");
        }, errors, ct);

        await SyncKindAsync(code, force, "bonus", async () =>
        {
            var fetch = await _adapter.GetBonusFinancingAsync(stock.Secucode, ct);
            if (fetch != null)
            {
                await ReplaceRangeAsync(_db.BonusFinancingYears.Where(x => x.Code == code),
                    fetch.Years.Select(y => new BonusFinancingYear
                    {
                        Code = code, Year = y.Year, TotalDividend = y.TotalDividend,
                        IpoNum = y.IpoNum, SeoNum = y.SeoNum, AllotmentNum = y.AllotmentNum
                    }));
                var years = fetch.Years.Where(y => y.TotalDividend > 0).ToList();
                var cumDiv = years.Sum(y => y.TotalDividend ?? 0);
                var summary = await _db.BonusFinancingSummaries.FindAsync(new object[] { code }, ct);
                double? ratio = null;
                if (fetch.CumulativeFinancing > 0 && cumDiv > 0) ratio = Math.Round(cumDiv / fetch.CumulativeFinancing.Value * 100, 1);
                if (summary == null)
                    _db.BonusFinancingSummaries.Add(new BonusFinancingSummary
                    {
                        Code = code, CumulativeDividend = cumDiv,
                        CumulativeFinancing = fetch.CumulativeFinancing,
                        DividendFinancingRatio = ratio, UpdatedAt = DateTime.Now
                    });
                else
                {
                    summary.CumulativeDividend = cumDiv;
                    summary.CumulativeFinancing = fetch.CumulativeFinancing;
                    summary.DividendFinancingRatio = ratio;
                    summary.UpdatedAt = DateTime.Now;
                }
                messages.Add($"累计分红 {cumDiv / 1e8:N1} 亿" + (fetch.CumulativeFinancing > 0 ? $"，累计融资 {fetch.CumulativeFinancing / 1e8:N1} 亿" : $"（{fetch.FinancingNote}）"));
            }
        }, errors, ct);

        await SyncKindAsync(code, force, "valuation", async () =>
        {
            // 增量：只追最近已有数据的空档；全量：回补 ValuationYears 年
            var last = await _db.Valuations.Where(x => x.Code == code).MaxAsync(x => (DateTime?)x.TradeDate, ct);
            var fromDate = (force || last == null) ? DateTime.Today.AddYears(-ValuationYears) : last.Value.AddDays(1);
            if (fromDate > DateTime.Today) { messages.Add("估值数据已是最新"); return; }
            var rows = await _adapter.GetValuationHistoryAsync(stock.Secucode, fromDate, ct);
            var existing = fromDate <= DateTime.Today.AddDays(-3)
                ? (await _db.Valuations.Where(x => x.Code == code && x.TradeDate >= fromDate).Select(x => x.TradeDate).ToListAsync(ct)).ToHashSet()
                : new HashSet<DateTime>();
            var newRows = rows.Where(x => !existing.Contains(x.TradeDate)).ToList();
            _db.Valuations.AddRange(newRows);
            if (force)
            {
                // 全量模式下清掉窗口外的旧数据，控制库体积
                var cutoff = DateTime.Today.AddYears(-ValuationYears);
                await _db.Valuations.Where(x => x.Code == code && x.TradeDate < cutoff).ExecuteDeleteAsync(ct);
            }
            messages.Add($"估值数据 +{newRows.Count} 天（自 {fromDate:yyyy-MM-dd}）");
        }, errors, ct);

        stock.LastSyncAt = DateTime.Now;
        await _db.SaveChangesAsync(ct);
        return new SyncResult(errors.Count == 0, code, messages, errors);
    }

    private async Task SyncKindAsync(string code, bool force, string kind,
        Func<Task> fetch, List<string> errors, CancellationToken ct)
    {
        var state = await _db.SyncStates.FirstOrDefaultAsync(x => x.Code == code && x.Kind == kind, ct);
        try
        {
            await fetch();
            if (state == null)
                _db.SyncStates.Add(new SyncState { Code = code, Kind = kind, LastSyncAt = DateTime.Now, Error = null });
            else
            {
                state.LastSyncAt = DateTime.Now;
                state.Error = null;
            }
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            errors.Add($"{kind}: {ex.Message}");
            if (state == null)
                _db.SyncStates.Add(new SyncState { Code = code, Kind = kind, LastSyncAt = null, Error = ex.Message });
            else { state.Error = ex.Message; }
            await _db.SaveChangesAsync(ct);
        }
    }

    private async Task ReplaceRangeAsync<T>(IQueryable<T> existing, IEnumerable<T> rows) where T : class
    {
        _db.RemoveRange(await existing.ToListAsync());
        _db.AddRange(rows);
        await _db.SaveChangesAsync();
    }

    /// <summary>同步股池内全部股票（顺序执行，避免触发接口限流）</summary>
    public async Task<List<SyncResult>> SyncPoolAsync(IEnumerable<string> codes, bool force = false, CancellationToken ct = default)
    {
        var results = new List<SyncResult>();
        foreach (var code in codes)
        {
            try { results.Add(await SyncStockAsync(code, force, ct)); }
            catch (Exception ex) { results.Add(new SyncResult(false, code, new List<string>(), new List<string> { ex.Message })); }
        }
        return results;
    }
}
