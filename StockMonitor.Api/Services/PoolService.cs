using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StockMonitor.Api.Adapters;
using StockMonitor.Api.Data;
using StockMonitor.Api.Entities;

namespace StockMonitor.Api.Services;

/// <summary>股池管理：添加/移除/分组/标签 + 搜索（代理数据源）</summary>
public class PoolService
{
    private readonly AppDbContext _db;
    private readonly IDataSourceAdapter _adapter;
    private readonly DataSyncService _sync;
    private readonly ValuationService _valuation;

    public PoolService(AppDbContext db, IDataSourceAdapter adapter, DataSyncService sync, ValuationService valuation)
    {
        _db = db; _adapter = adapter; _sync = sync; _valuation = valuation;
    }

    public Task<List<SearchResult>> SearchAsync(string keyword, CancellationToken ct = default)
        => _adapter.SearchAsync(keyword, ct);

    public async Task<Stock> AddAsync(string code, string name, string secucode, string market,
        string? category = null, string? tags = null, bool syncNow = true, CancellationToken ct = default)
    {
        var existing = await _db.Stocks.FindAsync(new object[] { code }, ct);
        if (existing != null) return existing;
        var stock = new Stock
        {
            Code = code, Name = name, Secucode = secucode, Market = market,
            Category = string.IsNullOrEmpty(category) ? "未分类" : category,
            Tags = tags, AddedAt = DateTime.Now,
        };
        _db.Stocks.Add(stock);
        await _db.SaveChangesAsync(ct);
        if (syncNow) await _sync.SyncStockAsync(code, true, ct);
        return stock;
    }

    /// <summary>批量添加（示例股池预装）</summary>
    public async Task<List<Stock>> AddManyAsync(IEnumerable<(string Code, string Name, string Secucode, string Market, string Category)> items, CancellationToken ct = default)
    {
        var added = new List<Stock>();
        foreach (var it in items)
        {
            if (await _db.Stocks.FindAsync(new object[] { it.Code }, ct) != null) continue;
            var stock = new Stock
            {
                Code = it.Code, Name = it.Name, Secucode = it.Secucode, Market = it.Market,
                Category = it.Category, AddedAt = DateTime.Now,
            };
            _db.Stocks.Add(stock);
            added.Add(stock);
        }
        await _db.SaveChangesAsync(ct);
        return added;
    }

    public async Task<bool> RemoveAsync(string code, CancellationToken ct = default)
    {
        var stock = await _db.Stocks.FindAsync(new object[] { code }, ct);
        if (stock == null) return false;
        _db.Stocks.Remove(stock);   // 级联删除全部关联数据
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<Stock?> UpdateAsync(string code, string? category, string? tags, string? note, CancellationToken ct = default)
    {
        var stock = await _db.Stocks.FindAsync(new object[] { code }, ct);
        if (stock == null) return null;
        if (category != null) stock.Category = category;
        if (tags != null) stock.Tags = tags;
        if (note != null) stock.Note = note;
        await _db.SaveChangesAsync(ct);
        return stock;
    }

    public Task<List<Stock>> GetAllAsync(CancellationToken ct = default)
        => _db.Stocks.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct);

    /// <summary>股池总览：每只股票的关键指标 + 估值状态 + 体检分（轻量版，不跑全量规则）</summary>
    public async Task<List<PoolOverviewItem>> GetOverviewAsync(CancellationToken ct = default)
    {
        var stocks = await _db.Stocks.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct);
        var result = new List<PoolOverviewItem>();
        var latestValuations = await _db.Valuations.AsNoTracking()
            .GroupBy(x => x.Code)
            .Select(g => g.OrderByDescending(x => x.TradeDate).First())
            .ToListAsync(ct);
        var valMap = latestValuations.ToDictionary(x => x.Code);

        foreach (var s in stocks)
        {
            var item = new PoolOverviewItem
            {
                Code = s.Code, Name = s.Name, Category = s.Category, Industry = s.Industry,
                Tags = string.IsNullOrEmpty(s.Tags) ? new List<string>() : JsonSerializer.Deserialize<List<string>>(s.Tags),
                LastSyncAt = s.LastSyncAt,
            };
            if (valMap.TryGetValue(s.Code, out var v))
            {
                item.Price = v.Close;
                item.PeTtm = v.PeTtm;
                item.Pb = v.Pb;
                item.MarketCapYi = v.TotalMarketCap / 1e8;
            }
            var latestAnnual = await _db.Performances.AsNoTracking()
                .Where(x => x.Code == s.Code && x.ReportDate.Month == 12).OrderByDescending(x => x.ReportDate).FirstOrDefaultAsync(ct);
            if (latestAnnual != null)
            {
                item.RevenueYi = latestAnnual.Revenue / 1e8;
                item.NetProfitYi = latestAnnual.NetProfit / 1e8;
                item.ProfitYoY = latestAnnual.NetProfitYoY;
                item.Roe = latestAnnual.Roe;
            }
            var latestPerf = await _db.Performances.AsNoTracking()
                .Where(x => x.Code == s.Code).OrderByDescending(x => x.ReportDate).FirstOrDefaultAsync(ct);
            if (latestPerf != null) item.LatestReport = latestPerf.ReportDateName;
            try
            {
                var dy = await _valuation.GetDividendYieldAsync(s.Code, ct);
                item.YieldTtm = dy.YieldTtm;
                var vst = await _valuation.GetStateAsync(s.Code, null, ct);
                item.PeState = vst.PeState;
            }
            catch { /* 单只失败不影响总览 */ }
            result.Add(item);
        }
        return result;
    }
}

public class PoolOverviewItem
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public string? Industry { get; set; }
    public List<string>? Tags { get; set; }
    public double? Price { get; set; }
    public double? PeTtm { get; set; }
    public double? Pb { get; set; }
    public double? MarketCapYi { get; set; }
    public double? RevenueYi { get; set; }
    public double? NetProfitYi { get; set; }
    public double? ProfitYoY { get; set; }
    public double? Roe { get; set; }
    public string? LatestReport { get; set; }
    public string? PeState { get; set; }
    public double? YieldTtm { get; set; }
    public DateTime? LastSyncAt { get; set; }
}
