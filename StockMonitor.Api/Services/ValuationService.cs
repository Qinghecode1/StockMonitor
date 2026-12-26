using Microsoft.EntityFrameworkCore;
using StockMonitor.Api.Data;
using StockMonitor.Api.Entities;

namespace StockMonitor.Api.Services;

// ———————————————————— DTO ————————————————————

/// <summary>均值±σ 通道统计</summary>
public record BandStats(
    double? Mean, double? Std,
    double? Lower1, double? Upper1, double? Lower2, double? Upper2,
    int Count, double? Min, double? Max);

/// <summary>估值状态综合</summary>
public record ValuationStateDto
{
    public string? Code { get; set; }
    public double? CurrentPe { get; set; }
    public BandStats? PeBand { get; set; }
    public string? PeState { get; set; }          // 低估/偏低/合理/偏高/高估/亏损无PE
    public double? PePercentile { get; set; }     // 当前 PE 在窗口内的分位（0~100）
    public double? CurrentPb { get; set; }
    public BandStats? PbBand { get; set; }
    public string? PbState { get; set; }
    public double? CurrentPs { get; set; }
    public double? CurrentPrice { get; set; }
    public double? Bps { get; set; }
    public double? TotalMarketCap { get; set; }   // 元
    public DateTime? LastTradeDate { get; set; }
}

/// <summary>市值-业绩叠加单点</summary>
public record McProfitPoint(int Year, double? NetProfit, double? MarketCap, double? ProfitYoY, double? McGrowth);

/// <summary>市值-业绩对照</summary>
public record McProfitDto(double? ProfitCagr, double? McCagr, double? Gap, string? Verdict, List<McProfitPoint> Points);

/// <summary>PE-增速匹配</summary>
public record PeGrowthDto(double? GrowthAvg3y, double? CurrentPe, double? FairPeCap, bool Matched, string? Comment);

/// <summary>DCF 结果</summary>
public record DcfDto(double Fcf, int GrowthYears, double GrowthRate, double PerpetualRate, double DiscountRate,
    double? TotalValue, double? PerShare, double? CurrentPrice, double? UpsidePct);

/// <summary>年度股息率点</summary>
public record DividendYieldPoint(int Year, double TotalDividend, double? Yield, double? PayoutRatio);

public record DividendYieldSeriesDto(double? YieldTtm, double? CurrentMarketCap, List<DividendYieldPoint> Points);

// ———————————————————— 服务 ————————————————————

/// <summary>估值分析：正态分布法（估值-01）、市值-业绩叠加（估值-09）、PE-增速（估值-02）、股息率（估值-10）、简易 DCF（估值-14）</summary>
public class ValuationService
{
    private readonly AppDbContext _db;
    private readonly SettingsService _settings;

    public ValuationService(AppDbContext db, SettingsService settings)
    {
        _db = db;
        _settings = settings;
    }

    private static BandStats MakeBand(List<double> values, double? current)
    {
        var v = values.Where(x => x > 0).OrderBy(x => x).ToList();
        if (v.Count < 30) return new BandStats(null, null, null, null, null, null, v.Count, v.Count > 0 ? v.Min() : null, v.Count > 0 ? v.Max() : null);
        var mean = v.Average();
        var std = Math.Sqrt(v.Sum(x => Math.Pow(x - mean, 2)) / (v.Count - 1));
        return new BandStats(
            Math.Round(mean, 2), Math.Round(std, 2),
            Math.Round(mean - std, 2), Math.Round(mean + std, 2),
            Math.Round(mean - 2 * std, 2), Math.Round(mean + 2 * std, 2),
            v.Count, Math.Round(v.First(), 2), Math.Round(v.Last(), 2));
    }

    private static string StateOf(double? current, BandStats? band)
    {
        if (current == null || band?.Mean == null || band.Std == null || band.Lower1 == null || band.Upper1 == null || band.Lower2 == null || band.Upper2 == null)
            return "数据不足";
        if (current <= band.Lower2) return "严重低估";
        if (current <= band.Lower1) return "低估";
        if (current <= band.Mean) return "偏低";
        if (current <= band.Upper1) return "合理";
        if (current <= band.Upper2) return "偏高";
        return "高估";
    }

    private static double? PercentileOf(double? current, List<double> values)
    {
        if (current == null || values.Count == 0) return null;
        return Math.Round((double)values.Count(v => v < current) * 100.0 / values.Count, 1);
    }

    /// <summary>估值状态总览（PE/PB 通道 + 当前值 + 分位）</summary>
    public async Task<ValuationStateDto> GetStateAsync(string code, int? windowYears = null, CancellationToken ct = default)
    {
        var years = windowYears ?? await _settings.GetIntAsync("valuation.window_years", 8);
        var from = DateTime.Today.AddYears(-years);
        var rows = await _db.Valuations.AsNoTracking()
            .Where(x => x.Code == code && x.TradeDate >= from)
            .OrderBy(x => x.TradeDate).ToListAsync(ct);
        if (rows.Count == 0) return new ValuationStateDto { Code = code, PeState = "无数据" };

        var peList = rows.Where(x => x.PeTtm > 0).Select(x => x.PeTtm!.Value).ToList();
        var pbList = rows.Where(x => x.Pb > 0).Select(x => x.Pb!.Value).ToList();
        var last = rows[^1];
        var peBand = MakeBand(peList, last.PeTtm);
        var pbBand = MakeBand(pbList, last.Pb);
        var latestPerf = await _db.Performances.AsNoTracking()
            .Where(x => x.Code == code).OrderByDescending(x => x.ReportDate).FirstOrDefaultAsync(ct);

        return new ValuationStateDto
        {
            Code = code,
            CurrentPe = last.PeTtm,
            PeBand = peBand,
            PeState = last.PeTtm <= 0 ? "亏损或微利" : StateOf(last.PeTtm, peBand),
            PePercentile = PercentileOf(last.PeTtm, peList),
            CurrentPb = last.Pb,
            PbBand = pbBand,
            PbState = StateOf(last.Pb, pbBand),
            CurrentPs = last.PsTtm,
            CurrentPrice = last.Close,
            Bps = latestPerf?.Bps,
            TotalMarketCap = last.TotalMarketCap,
            LastTradeDate = last.TradeDate,
        };
    }

    /// <summary>PE 历史通道数据（画图用）</summary>
    public async Task<object> GetPeChartAsync(string code, int? windowYears = null, string metric = "pe", CancellationToken ct = default)
    {
        var years = windowYears ?? await _settings.GetIntAsync("valuation.window_years", 8);
        var from = DateTime.Today.AddYears(-years);
        var rows = await _db.Valuations.AsNoTracking()
            .Where(x => x.Code == code && x.TradeDate >= from).OrderBy(x => x.TradeDate).ToListAsync(ct);
        List<double> vals; List<(DateTime d, double? v)> series;
        if (metric == "pb")
        {
            vals = rows.Where(x => x.Pb > 0).Select(x => x.Pb!.Value).ToList();
            series = rows.Select(x => (x.TradeDate, x.Pb)).ToList();
        }
        else if (metric == "ps")
        {
            vals = rows.Where(x => x.PsTtm > 0).Select(x => x.PsTtm!.Value).ToList();
            series = rows.Select(x => (x.TradeDate, x.PsTtm)).ToList();
        }
        else
        {
            vals = rows.Where(x => x.PeTtm > 0).Select(x => x.PeTtm!.Value).ToList();
            series = rows.Select(x => (x.TradeDate, x.PeTtm)).ToList();
        }
        var band = MakeBand(vals, null);
        var current = series.LastOrDefault().v;
        return new
        {
            metric, band,
            points = series.Select(x => new { date = x.d.ToString("yyyy-MM-dd"), value = x.v }),
            percentile = PercentileOf(current, vals),
            current,
            // 与 GetStateAsync 口径一致：当前值在均值±σ通道内的状态（PE 亏损情形同口径处理）
            state = metric == "pe" && current <= 0 ? "亏损或微利" : StateOf(current, band),
        };
    }

    /// <summary>市值 vs 净利润 5 年叠加（估值-09：市值涨幅远超业绩=泡沫，业绩涨市值不涨=机会）</summary>
    public async Task<McProfitDto> GetMarketCapVsProfitAsync(string code, int years = 5, CancellationToken ct = default)
    {
        var annual = await GetAnnualProfitsAsync(code, years + 1, ct);   // (year, profit)
        if (annual.Count < 2) return new McProfitDto(null, null, null, "业绩数据不足", new());

        // 每年年末最后一个交易日的总市值
        var valuations = await _db.Valuations.AsNoTracking().Where(x => x.Code == code).ToListAsync(ct);
        var points = new List<McProfitPoint>();
        foreach (var (year, profit) in annual)
        {
            var yearEnd = valuations.Where(x => x.TradeDate.Year == year && x.TotalMarketCap > 0)
                .OrderBy(x => x.TradeDate).LastOrDefault();
            points.Add(new McProfitPoint(year, profit, yearEnd?.TotalMarketCap, null, null));
        }
        for (int i = 1; i < points.Count; i++)
        {
            var p = points[i]; var prev = points[i - 1];
            if (prev.NetProfit > 0) p = p with { ProfitYoY = Math.Round(((p.NetProfit ?? 0) / prev.NetProfit.Value - 1) * 100, 1) };
            if (prev.MarketCap > 0) p = p with { McGrowth = Math.Round(((p.MarketCap ?? 0) / prev.MarketCap.Value - 1) * 100, 1) };
            points[i] = p;
        }
        var spanYears = points[^1].Year - points[0].Year;
        double? profitCagr = null, mcCagr = null;
        if (spanYears > 0 && points[0].NetProfit > 0 && points[^1].NetProfit > 0)
            profitCagr = Math.Round((Math.Pow((double)(points[^1].NetProfit!.Value / points[0].NetProfit!.Value), 1.0 / spanYears) - 1) * 100, 1);
        if (spanYears > 0 && points[0].MarketCap > 0 && points[^1].MarketCap > 0)
            mcCagr = Math.Round((Math.Pow((double)(points[^1].MarketCap!.Value / points[0].MarketCap!.Value), 1.0 / spanYears) - 1) * 100, 1);

        string? verdict = null;
        if (profitCagr != null && mcCagr != null)
        {
            var gap = mcCagr - profitCagr;
            verdict = gap switch
            {
                > 10 => $"市值增速超业绩 {gap:F1} 个百分点/年 —— 注意泡沫风险",
                < -5 => $"业绩增速超市值 {Math.Abs(gap.Value):F1} 个百分点/年 —— 背离机会",
                _ => "市值与业绩增长基本匹配",
            };
        }
        return new McProfitDto(profitCagr, mcCagr, profitCagr != null && mcCagr != null ? mcCagr - profitCagr : null, verdict, points);
    }

    /// <summary>PE-增速匹配（估值-02：按长期增速给 PE 上限）</summary>
    public async Task<PeGrowthDto> GetPeGrowthAsync(string code, CancellationToken ct = default)
    {
        var annuals = await _db.Performances.AsNoTracking()
            .Where(x => x.Code == code && x.ReportDate.Month == 12 && x.NetProfitYoY != null)
            .OrderByDescending(x => x.ReportDate).Take(3).ToListAsync(ct);
        if (annuals.Count == 0) return new PeGrowthDto(null, null, null, false, "年报数据不足");
        var growth = annuals.Average(x => x.NetProfitYoY!.Value);
        double cap = growth switch
        {
            < 5 => 10,
            < 10 => 12,
            < 15 => 15,
            < 20 => 25,
            < 30 => 30,
            _ => 35,
        };
        var latestVal = await _db.Valuations.AsNoTracking().Where(x => x.Code == code).OrderByDescending(x => x.TradeDate).FirstOrDefaultAsync(ct);
        var pe = latestVal?.PeTtm;
        var comment = pe == null ? "无当前 PE" :
            pe <= cap ? $"当前 PE {pe:F1} ≤ 增速支撑上限 {cap:F0}" :
            $"当前 PE {pe:F1} 超过增速 {growth:F1}% 能支撑的上限 {cap:F0}，需更高增长消化";
        return new PeGrowthDto(Math.Round(growth, 1), pe, cap, pe != null && pe <= cap, comment);
    }

    /// <summary>简易 DCF（估值-14：自由现金流折现，参数前端可调）</summary>
    public async Task<DcfDto> GetDcfAsync(string code, double? growthRate = null, int? growthYears = null,
        double? perpetualRate = null, double? discountRate = null, CancellationToken ct = default)
    {
        var ocf = await _db.CashFlows.AsNoTracking()
            .Where(x => x.Code == code && x.ReportDate.Month == 12).OrderByDescending(x => x.ReportDate).FirstOrDefaultAsync(ct);
        var latestPerf = await _db.Performances.AsNoTracking()
            .Where(x => x.Code == code).OrderByDescending(x => x.ReportDate).FirstOrDefaultAsync(ct);
        var stock = await _db.Stocks.FindAsync(new object[] { code }, ct);
        if (ocf == null || stock == null) return new DcfDto(0, 0, 0, 0, 0, null, null, null, null);

        var fcf = (ocf.NetCashOperate ?? 0) - (ocf.Capex ?? 0);
        var gy = growthYears ?? 5;
        var gr = growthRate ?? 10;
        var pr = perpetualRate ?? 3;
        var dr = discountRate ?? 8;

        double pv = 0;
        var baseFcf = fcf;
        for (int t = 1; t <= gy; t++)
            pv += baseFcf * Math.Pow(1 + gr / 100, t) / Math.Pow(1 + dr / 100, t);
        var terminalFcf = baseFcf * Math.Pow(1 + gr / 100, gy);
        if (dr > pr)
        {
            var terminalValue = terminalFcf * (1 + pr / 100) / ((dr - pr) / 100);
            pv += terminalValue / Math.Pow(1 + dr / 100, gy);
        }
        var shares = stock.TotalShares ?? 0;
        if (shares == 0) shares = (long)((latestPerf?.Eps > 0 ? latestPerf.NetProfit / latestPerf.Eps : 0) ?? 0);
        var perShare = shares > 0 ? (double?)pv / shares : null;
        var latestVal = await _db.Valuations.AsNoTracking().Where(x => x.Code == code).OrderByDescending(x => x.TradeDate).FirstOrDefaultAsync(ct);
        var price = latestVal?.Close;
        var upside = price > 0 && perShare > 0 ? (double?)Math.Round((perShare.Value / price.Value - 1) * 100, 1) : null;

        return new DcfDto(Math.Round(fcf / 1e8, 1), gy, gr, pr, dr,
            Math.Round(pv / 1e8, 0), perShare.HasValue ? Math.Round(perShare.Value, 1) : null, price, upside);
    }

    /// <summary>年度股息率序列 + TTM 股息率（估值-10/23/24）</summary>
    public async Task<DividendYieldSeriesDto> GetDividendYieldAsync(string code, CancellationToken ct = default)
    {
        var divs = await _db.Dividends.AsNoTracking().Where(x => x.Code == code).ToListAsync(ct);
        var valuations = await _db.Valuations.AsNoTracking().Where(x => x.Code == code).ToListAsync(ct);
        var perfs = await _db.Performances.AsNoTracking().Where(x => x.Code == code && x.ReportDate.Month == 12).ToListAsync(ct);

        // 实施完成的分红按除权日所属年聚合（对应"年度分红金额/对应周期市值"）
        var implemented = divs.Where(x => x.ExDividendDate != null && x.PretaxPer10Shares > 0).ToList();
        var byYear = implemented.GroupBy(x => x.ExDividendDate!.Value.Year).OrderBy(g => g.Key).ToList();

        var points = new List<DividendYieldPoint>();
        foreach (var g in byYear)
        {
            var year = g.Key;
            var totalDiv = g.Sum(x => (x.PretaxPer10Shares ?? 0) / 10 * (x.TotalShares ?? 0));
            var yearEndMc = valuations.Where(x => x.TradeDate.Year == year && x.TotalMarketCap > 0)
                .OrderBy(x => x.TradeDate).LastOrDefault()?.TotalMarketCap;
            var yield = yearEndMc > 0 ? (double?)Math.Round(totalDiv / yearEndMc.Value * 100, 2) : null;
            var np = perfs.FirstOrDefault(x => x.ReportDate.Year == year)?.NetProfit;
            var payout = np > 0 ? (double?)Math.Round(totalDiv / np.Value * 100, 1) : null;
            points.Add(new DividendYieldPoint(year, Math.Round(totalDiv / 1e8, 2), yield, payout));
        }

        // TTM：最近 12 个月除权日内的分红 / 当前总市值
        var cutoff = DateTime.Today.AddYears(-1);
        var ttmDiv = implemented.Where(x => x.ExDividendDate >= cutoff).Sum(x => (x.PretaxPer10Shares ?? 0) / 10 * (x.TotalShares ?? 0));
        var latestMc = valuations.Where(x => x.TotalMarketCap > 0).OrderBy(x => x.TradeDate).LastOrDefault()?.TotalMarketCap;
        var yieldTtm = latestMc > 0 ? (double?)Math.Round(ttmDiv / latestMc.Value * 100, 2) : null;

        return new DividendYieldSeriesDto(yieldTtm, latestMc, points);
    }

    /// <summary>年报净利润序列 (year, profit)</summary>
    public async Task<List<(int Year, double Profit)>> GetAnnualProfitsAsync(string code, int years, CancellationToken ct = default)
    {
        var rows = await _db.Performances.AsNoTracking()
            .Where(x => x.Code == code && x.ReportDate.Month == 12 && x.NetProfit != null)
            .OrderByDescending(x => x.ReportDate).Take(years).ToListAsync(ct);
        return rows.Select(x => (x.ReportDate.Year, x.NetProfit!.Value)).OrderBy(x => x.Year).ToList();
    }
}
