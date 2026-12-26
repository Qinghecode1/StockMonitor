using Microsoft.EntityFrameworkCore;
using StockMonitor.Api.Data;
using StockMonitor.Api.Entities;

namespace StockMonitor.Api.Services;

// ———————————————————— DTO ————————————————————

public record HoldingDto(
    long Id, string Code, string Name, DateTime BuyDate, double BuyPrice, double Shares,
    string? Reason, string? ReasonStatus, bool IsActive, DateTime? SellDate, double? SellPrice, string? Note,
    double? CurrentPrice, double? MarketValue, double? Cost, double? Pnl, double? PnlPct,
    double? DividendReceived, double? RealYield, string? Category);

public record PortfolioSummaryDto
{
    public double TotalMarketValue { get; set; }
    public double TotalCost { get; set; }
    public double TotalPnl { get; set; }
    public double? TotalPnlPct { get; set; }
    /// <summary>持仓真实股息率 = 近一年收到分红 / 当前市值</summary>
    public double? RealYield { get; set; }
    public double? TrailingDividend { get; set; }
    public Dictionary<string, double> CategoryRatio { get; set; } = new();   // 红利/蓝筹/创新/未分类 -> 市值占比
    public string? AllocationHint { get; set; }
    public List<HoldingDto> Holdings { get; set; } = new();
    /// <summary>总资产股息率目标参考（组合与仓位-11：4%~5%）</summary>
    public string? PassiveIncomeHint { get; set; }
}

// ———————————————————— 服务 ————————————————————

/// <summary>持仓管理（买卖一致性原则的落点：记录买入理由并跟踪状态）</summary>
public class PortfolioService
{
    private readonly AppDbContext _db;
    public PortfolioService(AppDbContext db) { _db = db; }

    public async Task<Holding> AddAsync(string code, DateTime buyDate, double buyPrice, double shares,
        string? reason, string? note, CancellationToken ct = default)
    {
        var holding = new Holding
        {
            Code = code, BuyDate = buyDate, BuyPrice = buyPrice, Shares = shares,
            Reason = reason, Note = note, IsActive = true, CreatedAt = DateTime.Now,
        };
        _db.Holdings.Add(holding);
        await _db.SaveChangesAsync(ct);
        return holding;
    }

    public async Task<Holding?> CloseAsync(long id, DateTime sellDate, double sellPrice, CancellationToken ct = default)
    {
        var h = await _db.Holdings.FindAsync(new object[] { id }, ct);
        if (h == null) return null;
        h.IsActive = false;
        h.SellDate = sellDate;
        h.SellPrice = sellPrice;
        await _db.SaveChangesAsync(ct);
        return h;
    }

    public async Task<Holding?> UpdateReasonAsync(long id, string? reason, string? reasonStatus, CancellationToken ct = default)
    {
        var h = await _db.Holdings.FindAsync(new object[] { id }, ct);
        if (h == null) return null;
        if (reason != null) h.Reason = reason;
        if (reasonStatus != null) h.ReasonStatus = reasonStatus;
        await _db.SaveChangesAsync(ct);
        return h;
    }

    public async Task<bool> DeleteAsync(long id, CancellationToken ct = default)
    {
        var h = await _db.Holdings.FindAsync(new object[] { id }, ct);
        if (h == null) return false;
        _db.Holdings.Remove(h);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<PortfolioSummaryDto> GetSummaryAsync(CancellationToken ct = default)
    {
        var holdings = await _db.Holdings.AsNoTracking().ToListAsync(ct);
        var stocks = await _db.Stocks.AsNoTracking().ToDictionaryAsync(x => x.Code, ct);
        var latestVals = await _db.Valuations.AsNoTracking()
            .GroupBy(x => x.Code).Select(g => g.OrderByDescending(x => x.TradeDate).First()).ToListAsync(ct);
        var valMap = latestVals.ToDictionary(x => x.Code);
        var divs = await _db.Dividends.AsNoTracking().ToListAsync(ct);

        var dtos = new List<HoldingDto>();
        double totalMc = 0, totalCost = 0, totalDiv = 0;
        var catMc = new Dictionary<string, double>();
        var cutoff = DateTime.Today.AddYears(-1);

        foreach (var h in holdings)
        {
            var name = stocks.GetValueOrDefault(h.Code)?.Name ?? h.Code;
            var cat = stocks.GetValueOrDefault(h.Code)?.Category ?? "未分类";
            double? price = h.IsActive ? valMap.GetValueOrDefault(h.Code)?.Close : h.SellPrice;
            double? mc = h.IsActive ? price * h.Shares : h.SellPrice * h.Shares;
            double cost = h.BuyPrice * h.Shares;
            double? pnl = mc - cost;
            double? pnlPct = cost > 0 ? Math.Round((pnl ?? 0) / cost * 100, 2) : null;

            // 持有期间收到的分红（除权日 >= 买入日；近一年口径用于真实股息率）
            var received = divs
                .Where(x => x.Code == h.Code && x.ExDividendDate != null && x.ExDividendDate >= h.BuyDate && x.PretaxPer10Shares > 0)
                .Sum(x => (x.PretaxPer10Shares ?? 0) / 10 * h.Shares);
            var trailing = divs
                .Where(x => x.Code == h.Code && x.ExDividendDate >= cutoff && x.ExDividendDate >= h.BuyDate && x.PretaxPer10Shares > 0)
                .Sum(x => (x.PretaxPer10Shares ?? 0) / 10 * h.Shares);
            double? realYield = h.IsActive && mc > 0 ? Math.Round(trailing / mc.Value * 100, 2) : null;

            dtos.Add(new HoldingDto(h.Id, h.Code, name, h.BuyDate, h.BuyPrice, h.Shares, h.Reason, h.ReasonStatus,
                h.IsActive, h.SellDate, h.SellPrice, h.Note, price,
                h.IsActive ? (double?)Math.Round(mc ?? 0, 0) : null, Math.Round(cost, 0),
                h.IsActive ? (double?)Math.Round(pnl ?? 0, 0) : null, pnlPct,
                h.IsActive ? (double?)Math.Round(received, 0) : null, realYield, cat));

            if (h.IsActive)
            {
                totalMc += mc ?? 0;
                totalCost += cost;
                totalDiv += trailing;
                catMc[cat] = catMc.GetValueOrDefault(cat) + (mc ?? 0);
            }
        }

        var ratio = catMc.ToDictionary(kv => kv.Key, kv => totalMc > 0 ? Math.Round(kv.Value / totalMc * 100, 1) : 0);
        string? hint = null;
        if (ratio.Count > 0)
        {
            var (hl, bc, cx) = (ratio.GetValueOrDefault("红利"), ratio.GetValueOrDefault("蓝筹"), ratio.GetValueOrDefault("创新"));
            hint = $"当前配比 红利:{hl:F0}% 蓝筹:{bc:F0}% 创新:{cx:F0}%（参考：防御型 70/30/0，稳健型 50/40/10，积极型 30/50/20）";
        }
        var realYieldTotal = totalMc > 0 ? (double?)Math.Round(totalDiv / totalMc * 100, 2) : null;
        var passive = totalMc > 0 ? $"当前市值 {totalMc / 1e4:N1} 万 × 真实股息率 {realYieldTotal}% ≈ 年被动现金流 {(totalMc * realYieldTotal / 100 / 1e4):N2} 万" : null;

        return new PortfolioSummaryDto
        {
            TotalMarketValue = Math.Round(totalMc, 0),
            TotalCost = Math.Round(totalCost, 0),
            TotalPnl = Math.Round(totalMc - totalCost, 0),
            TotalPnlPct = totalCost > 0 ? Math.Round((totalMc - totalCost) / totalCost * 100, 2) : null,
            RealYield = realYieldTotal,
            TrailingDividend = Math.Round(totalDiv, 0),
            CategoryRatio = ratio,
            AllocationHint = hint,
            Holdings = dtos.OrderByDescending(x => x.IsActive).ThenBy(x => x.Code).ToList(),
            PassiveIncomeHint = passive,
        };
    }
}
