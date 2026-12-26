using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using StockMonitor.Api.Adapters;
using StockMonitor.Api.Data;
using StockMonitor.Api.Entities;

namespace StockMonitor.Api.Services;

// ———————————————————— DTO ————————————————————

public record AnnualPoint(int Year, double? Revenue, double? RevenueYoY, double? NetProfit, double? NetProfitYoY,
    double? DeductProfit, double? DeductYoY, double? Roe, double? GrossMargin, double? NetMargin, double? DebtRatio);

public record QuarterlyPoint(string Label, DateTime ReportDate, double? Revenue, double? RevenueYoY, double? NetProfit,
    double? ProfitYoY, double? QRevenueYoY, double? QProfitYoY, double? QRevenueQoQ, double? QProfitQoQ, double? Roe, double? GrossMargin);

/// <summary>资产负债排雷三件套单期</summary>
public record BalancePoint(string Label, DateTime ReportDate, double? Cash, double? ShortDebt, double? Receivable,
    double? Inventory, double? Goodwill, double? ContractLiab, double? TotalAssets, double? TotalLiab, double? ParentEquity,
    double? MonetaryFunds, double? TradeFinAsset);

public record BalanceAnalysisDto(string? Verdict, List<string> Flags, List<BalancePoint> Points);

public record DividendYearPoint(int Year, double TotalDividend, double? PayoutRatio, double? YieldYearEnd, int DivCount);

public record DividendAnalysisDto
{
    public double? YieldTtm { get; set; }
    public double? CumulativeDividend { get; set; }      // 亿
    public double? CumulativeFinancing { get; set; }     // 亿
    public double? DividendFinancingRatio { get; set; }  // %
    public string? FinancingNote { get; set; }
    public double? DivGrowthCagr5 { get; set; }          // 近5年分红总额复合增速 %
    public int ContinuousYears { get; set; }             // 连续分红年数
    public List<DividendYearPoint> Points { get; set; } = new();
    public List<DividendRecord> Recent { get; set; } = new();
}

// ———————————————————— 服务 ————————————————————

/// <summary>业绩趋势 / 利润趋势 / 资产负债表分析 / 分红分析</summary>
public class AnalysisService
{
    private readonly AppDbContext _db;
    private readonly IDataSourceAdapter _adapter;
    public AnalysisService(AppDbContext db, IDataSourceAdapter adapter) { _db = db; _adapter = adapter; }

    // 前复权日K进程内缓存：qfq 基准随最新分红漂移，落库会过期，故实时取 + 短 TTL
    private static readonly ConcurrentDictionary<string, (DateTime At, List<(DateTime Date, double Close)> Rows)> KlineCache = new();
    private static readonly TimeSpan KlineCacheTtl = TimeSpan.FromMinutes(10);

    /// <summary>年度指标序列（业绩趋势+利润趋势共用）</summary>
    public async Task<List<AnnualPoint>> GetAnnualSeriesAsync(string code, int years = 11, CancellationToken ct = default)
    {
        var rows = await _db.Performances.AsNoTracking()
            .Where(x => x.Code == code && x.ReportDate.Month == 12)
            .OrderByDescending(x => x.ReportDate).Take(years).ToListAsync(ct);
        return rows.Select(x => new AnnualPoint(
            x.ReportDate.Year, Cut(x.Revenue), x.RevenueYoY, Cut(x.NetProfit), x.NetProfitYoY,
            Cut(x.DeductProfit), x.DeductProfitYoY, x.Roe, x.GrossMargin, x.NetMargin, x.DebtRatio
        )).OrderBy(x => x.Year).ToList();
    }

    /// <summary>近 N 期报告（含单季同比/环比，东财直出）</summary>
    public async Task<List<QuarterlyPoint>> GetQuarterlySeriesAsync(string code, int count = 12, CancellationToken ct = default)
    {
        var rows = await _db.Performances.AsNoTracking()
            .Where(x => x.Code == code).OrderByDescending(x => x.ReportDate).Take(count).ToListAsync(ct);

        // 单季绝对值 = 累计值差分（同一年内：Q1=累计，Qn=累计n - 累计n-1）
        var list = rows.OrderBy(x => x.ReportDate).ToList();
        var qRevenue = new Dictionary<DateTime, double?>();
        var qProfit = new Dictionary<DateTime, double?>();
        for (int i = 0; i < list.Count; i++)
        {
            var cur = list[i];
            var prevSameYear = list.Take(i).LastOrDefault(x => x.ReportDate.Year == cur.ReportDate.Year && x.ReportDate < cur.ReportDate);
            if (prevSameYear != null && cur.Revenue.HasValue && prevSameYear.Revenue.HasValue)
                qRevenue[cur.ReportDate] = cur.Revenue.Value - prevSameYear.Revenue.Value;
            else qRevenue[cur.ReportDate] = cur.Revenue;
            if (prevSameYear != null && cur.NetProfit.HasValue && prevSameYear.NetProfit.HasValue)
                qProfit[cur.ReportDate] = cur.NetProfit.Value - prevSameYear.NetProfit.Value;
            else qProfit[cur.ReportDate] = cur.NetProfit;
        }

        return rows.Select(x => new QuarterlyPoint(
            x.ReportDateName, x.ReportDate, Cut(qRevenue.GetValueOrDefault(x.ReportDate)), x.RevenueYoY,
            Cut(qProfit.GetValueOrDefault(x.ReportDate)), x.NetProfitYoY,
            x.QRevenueYoY, x.QProfitYoY, x.QRevenueQoQ, x.QProfitQoQ, x.Roe, x.GrossMargin
        )).OrderBy(x => x.ReportDate).ToList();
    }

    /// <summary>资产负债表排雷分析（财务质量-16/17/18 三件套 + 商誉/存货）</summary>
    public async Task<BalanceAnalysisDto> GetBalanceAnalysisAsync(string code, int periods = 12, CancellationToken ct = default)
    {
        var rows = await _db.BalanceSheets.AsNoTracking()
            .Where(x => x.Code == code).OrderByDescending(x => x.ReportDate).Take(periods).ToListAsync(ct);
        var flags = new List<string>();
        if (rows.Count == 0) return new BalanceAnalysisDto("无资产负债数据", flags, new List<BalancePoint>());

        var latest = rows[0];
        var cash = (latest.MonetaryFunds ?? 0) + (latest.TradeFinAsset ?? 0);
        var receivable = (latest.AccountsRece ?? 0) + (latest.NoteRece ?? 0);
        var shortDebt = (latest.ShortLoan ?? 0) + (latest.NotePayable ?? 0) + (latest.AccountsPayable ?? 0) + (latest.NoncurrentLiab1Year ?? 0);

        string verdict;
        if (cash < shortDebt)
        {
            verdict = "现金盖不住短期债务，分红可持续性存疑，重点关注";
            flags.Add("现金 < 短期借款 + 应付票据 + 应付账款 + 一年内到期的非流动负债");
        }
        else verdict = "现金可以覆盖短期债务";

        if (cash < receivable)
        {
            verdict += "；现金 < 应收账款，白条子偏多、产品定价权存疑";
            flags.Add("现金 < 应收账款（产品定价权存疑）");
        }
        if (latest.OtherRece > cash && latest.OtherRece > 0)
            flags.Add("其他应收款大于现金：警惕资金占用");
        if (latest.LongPrepaidExpense > latest.TotalAssets * 0.02 && latest.LongPrepaidExpense > 0)
            flags.Add("长期待摊费用占比偏高，需关注");
        if (latest.Goodwill > latest.TotalAssets * 0.2 && latest.Goodwill > 0)
            flags.Add($"商誉占净资产 {(latest.Goodwill / Math.Max(latest.TotalParentEquity ?? 1, 1) * 100):F0}%：关注收购合理性");

        var points = rows.Select(x => new BalancePoint(
            x.ReportDate.ToString("yyyy-MM") + (x.ReportDate.Month == 12 ? "年报" : ""),
            x.ReportDate,
            Cut((x.MonetaryFunds ?? 0) + (x.TradeFinAsset ?? 0)),
            Cut((x.ShortLoan ?? 0) + (x.NotePayable ?? 0) + (x.AccountsPayable ?? 0) + (x.NoncurrentLiab1Year ?? 0)),
            Cut((x.AccountsRece ?? 0) + (x.NoteRece ?? 0)),
            Cut(x.Inventory), Cut(x.Goodwill), Cut(x.ContractLiab),
            Cut(x.TotalAssets), Cut(x.TotalLiabilities), Cut(x.TotalParentEquity),
            Cut(x.MonetaryFunds), Cut(x.TradeFinAsset)
        )).OrderBy(x => x.ReportDate).ToList();

        return new BalanceAnalysisDto(verdict, flags, points);
    }

    /// <summary>分红分析（估值-10/23/24、财务质量-05/10/27/28）</summary>
    public async Task<DividendAnalysisDto> GetDividendAnalysisAsync(string code, CancellationToken ct = default)
    {
        var divs = await _db.Dividends.AsNoTracking().Where(x => x.Code == code).ToListAsync(ct);
        var perfs = await _db.Performances.AsNoTracking().Where(x => x.Code == code && x.ReportDate.Month == 12).ToListAsync(ct);
        var valuations = await _db.Valuations.AsNoTracking().Where(x => x.Code == code).ToListAsync(ct);
        var summary = await _db.BonusFinancingSummaries.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code, ct);

        var implemented = divs.Where(x => x.ExDividendDate != null && x.PretaxPer10Shares > 0).ToList();
        var byYear = implemented.GroupBy(x => x.ExDividendDate!.Value.Year).OrderBy(g => g.Key).ToList();

        var points = new List<DividendYearPoint>();
        foreach (var g in byYear)
        {
            var year = g.Key;
            var totalDiv = g.Sum(x => (x.PretaxPer10Shares ?? 0) / 10 * (x.TotalShares ?? 0));
            var np = perfs.FirstOrDefault(x => x.ReportDate.Year == year)?.NetProfit;
            var mc = valuations.Where(x => x.TradeDate.Year == year && x.TotalMarketCap > 0)
                .OrderBy(x => x.TradeDate).LastOrDefault()?.TotalMarketCap;
            points.Add(new DividendYearPoint(year, Math.Round(totalDiv / 1e8, 2),
                np > 0 ? Math.Round(totalDiv / np.Value * 100, 1) : null,
                mc > 0 ? Math.Round(totalDiv / mc.Value * 100, 2) : null, g.Count()));
        }

        // 连续分红年数 & 近5年分红复合增速
        int continuous = 0;
        var todayYear = DateTime.Today.Year;
        for (int y = todayYear; y >= 1990; y--)
        {
            if (points.Any(p => p.Year == y && p.TotalDividend > 0)) continuous++;
            else if (y < todayYear) break;
        }
        double? cagr5 = null;
        var recent5 = points.Where(p => p.Year >= todayYear - 6 && p.Year <= todayYear - 1).ToList();
        if (recent5.Count >= 4)
        {
            var first = recent5.First().TotalDividend;
            var last = recent5.Last().TotalDividend;
            if (first > 0 && last > 0)
                cagr5 = Math.Round((Math.Pow(last / first, 1.0 / (recent5.Count - 1)) - 1) * 100, 1);
        }

        // TTM 股息率
        var cutoff = DateTime.Today.AddYears(-1);
        var ttmDiv = implemented.Where(x => x.ExDividendDate >= cutoff).Sum(x => (x.PretaxPer10Shares ?? 0) / 10 * (x.TotalShares ?? 0));
        var latestMc = valuations.Where(x => x.TotalMarketCap > 0).OrderBy(x => x.TradeDate).LastOrDefault()?.TotalMarketCap;

        return new DividendAnalysisDto
        {
            YieldTtm = latestMc > 0 ? Math.Round(ttmDiv / latestMc.Value * 100, 2) : null,
            CumulativeDividend = summary?.CumulativeDividend / 1e8,
            CumulativeFinancing = summary?.CumulativeFinancing / 1e8,
            DividendFinancingRatio = summary?.DividendFinancingRatio,
            FinancingNote = summary == null ? "未同步" : "累计分红为接口口径",
            DivGrowthCagr5 = cagr5,
            ContinuousYears = continuous,
            Points = points,
            Recent = divs.OrderByDescending(x => x.PlanNoticeDate).Take(15).ToList(),
        };
    }

    /// <summary>
    /// 每日收盘价序列（业绩趋势图叠加股价用）。
    /// fq=none：库内 Valuations.Close（不复权）；fq=qfq：东财日K fqt=1 实时取（前复权，带缓存）。
    /// </summary>
    public async Task<object> GetDailyPriceAsync(string code, string fq = "none", CancellationToken ct = default)
    {
        if (fq == "qfq")
        {
            var stock = await _db.Stocks.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code, ct);
            if (stock == null) return new List<object>();
            if (!KlineCache.TryGetValue(code, out var hit) || DateTime.Now - hit.At > KlineCacheTtl)
            {
                var from = DateTime.Today.AddYears(-DataSyncService.ValuationYears);
                var rows = await _adapter.GetDailyKlineAsync(stock.Secucode, from, 1, ct);
                hit = (DateTime.Now, rows);
                KlineCache[code] = hit;
            }
            return hit.Rows.Select(x => new { date = x.Date.ToString("yyyy-MM-dd"), close = x.Close }).ToList();
        }

        var vals = await _db.Valuations.AsNoTracking()
            .Where(x => x.Code == code && x.Close > 0)
            .OrderBy(x => x.TradeDate)
            .Select(x => new { x.TradeDate, x.Close })
            .ToListAsync(ct);
        return vals.Select(x => new { date = x.TradeDate.ToString("yyyy-MM-dd"), close = x.Close }).ToList();
    }

    private static double? Cut(double? v) => v.HasValue ? Math.Round(v.Value / 1e8, 2) : null;
}
