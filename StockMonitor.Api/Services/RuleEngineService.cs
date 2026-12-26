using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StockMonitor.Api.Data;
using StockMonitor.Api.Entities;

namespace StockMonitor.Api.Services;

// ———————————————————— DTO ————————————————————

public record RuleResultDto(
    string Id, string Category, string Priority, string Type, string Title,
    string Status,          // pass / warn / fail / manual / nodata
    string? Detail,         // 带数字的判断依据
    string Source,
    string? FailHint);

public record HealthReportDto
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public int PassCount { get; set; }
    public int WarnCount { get; set; }
    public int FailCount { get; set; }
    public int ManualCount { get; set; }
    /// <summary>★ 核心规则通过率（0~100，只算可自动计算的）</summary>
    public double? CoreScore { get; set; }
    /// <summary>结论一句话</summary>
    public string? Verdict { get; set; }
    public List<RuleResultDto> Results { get; set; } = new();
    public DateTime GeneratedAt { get; set; } = DateTime.Now;
}

// ———————————————————— 引擎 ————————————————————

/// <summary>
/// 规则引擎：手册的可执行版。计算指标 → 逐条核对 rules.json → PASS/FAIL/WARN/MANUAL + 数字依据。
/// </summary>
public class RuleEngineService
{
    private readonly AppDbContext _db;
    private readonly SettingsService _settings;
    private readonly ValuationService _valuation;

    private static List<RuleDef>? _rules;
    private static string? _ruleVersion;

    public RuleEngineService(AppDbContext db, SettingsService settings, ValuationService valuation)
    {
        _db = db; _settings = settings; _valuation = valuation;
    }

    private class RuleDef
    {
        public string Id { get; set; } = "";
        public string Category { get; set; } = "";
        public string Priority { get; set; } = "";
        public string Type { get; set; } = "";
        public string Title { get; set; } = "";
        public string? Metric { get; set; }
        public string? Op { get; set; }
        public string? Threshold { get; set; }
        public string Unit { get; set; } = "";
        public string Source { get; set; } = "";
        public string? FailHint { get; set; }
        public bool SoftRule { get; set; }
        public bool ManualIfMissing { get; set; }
        public bool WarnIfBelow { get; set; }
        public Dictionary<string, string>? ThresholdByCategory { get; set; }
        public Dictionary<string, double>? StateMap { get; set; }
    }

    private async Task<(List<RuleDef> Calc, List<RuleDef> Manual)> LoadRulesAsync()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Rules", "rules.json");
        if (_rules == null || _ruleVersion != File.GetLastWriteTimeUtc(path).Ticks.ToString())
        {
            var doc = JsonDocument.Parse(await File.ReadAllTextAsync(path));
            var arr = doc.RootElement.GetProperty("rules");
            _rules = JsonSerializer.Deserialize<List<RuleDef>>(arr.GetRawText(), new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString
            }) ?? new();
            _ruleVersion = File.GetLastWriteTimeUtc(path).Ticks.ToString();
        }
        return (_rules.Where(r => r.Type == "calc").ToList(), _rules.Where(r => r.Type != "calc").ToList());
    }

    // ———— 指标计算 ————

    private class Metrics
    {
        public double? ListedYears;
        public double? LatestProfitYi;
        public double? RevenueGrowth5y;
        public double? ProfitGrowth5y;
        public double? RoeLatest;
        public double? DebtRatio;
        public double? CashYi;
        public double? ShortDebtYi;
        public double? ReceivableYi;
        public double? CashVsShortDebt;
        public double? CashVsReceivable;
        public double? OcfYi;
        public double? OcfVsProfit;
        public double? FcfYi;
        public double? GoodwillToEquity;
        public double? AuditOpinionOk;
        public double? ContinuousDividendYears;
        public double? DividendFinancingRatio;
        public double? YieldTtm;
        public double? PeTtm;
        public double? PeStateScore;
        public double? PsTtm;
        public double? PriceOverBps;
    }

    private async Task<Metrics> ComputeMetricsAsync(string code, CancellationToken ct)
    {
        var m = new Metrics();
        var stock = await _db.Stocks.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code, ct);
        if (stock?.ListingDate != null) m.ListedYears = Math.Round((DateTime.Today - stock.ListingDate.Value).TotalDays / 365.25, 1);

        var annuals = await _db.Performances.AsNoTracking()
            .Where(x => x.Code == code && x.ReportDate.Month == 12).OrderByDescending(x => x.ReportDate).ToListAsync(ct);
        if (annuals.Count > 0)
        {
            var latest = annuals[0];
            m.LatestProfitYi = latest.NetProfit / 1e8;
            m.RoeLatest = latest.Roe;
            m.DebtRatio = latest.DebtRatio;
            var rev5 = annuals.FirstOrDefault(x => x.ReportDate.Year == latest.ReportDate.Year - 5);
            if (rev5?.Revenue > 0) m.RevenueGrowth5y = Math.Round(((latest.Revenue ?? 0) / rev5.Revenue!.Value - 1) * 100, 1);
            var np5 = annuals.FirstOrDefault(x => x.ReportDate.Year == latest.ReportDate.Year - 5);
            if (np5?.NetProfit > 0) m.ProfitGrowth5y = Math.Round(((latest.NetProfit ?? 0) / np5.NetProfit!.Value - 1) * 100, 1);
        }

        var bs = await _db.BalanceSheets.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code, x => x.ReportDate);
        if (bs != null)
        {
            var cash = (bs.MonetaryFunds ?? 0) + (bs.TradeFinAsset ?? 0);
            var shortDebt = (bs.ShortLoan ?? 0) + (bs.NotePayable ?? 0) + (bs.AccountsPayable ?? 0) + (bs.NoncurrentLiab1Year ?? 0);
            var receivable = (bs.AccountsRece ?? 0) + (bs.NoteRece ?? 0);
            m.CashYi = cash / 1e8;
            m.ShortDebtYi = shortDebt / 1e8;
            m.ReceivableYi = receivable / 1e8;
            if (shortDebt > 0) m.CashVsShortDebt = Math.Round(cash / shortDebt, 2);
            else if (cash > 0) m.CashVsShortDebt = 99;    // 无短期债务 = 通过
            if (receivable > 0) m.CashVsReceivable = Math.Round(cash / receivable, 2);
            else if (cash > 0) m.CashVsReceivable = 99;
            if (bs.TotalParentEquity > 0) m.GoodwillToEquity = Math.Round((bs.Goodwill ?? 0) / bs.TotalParentEquity.Value * 100, 1);
            // 审计意见只在年报记录上有值，取最新年报的
            var bsAnnual = await _db.BalanceSheets.AsNoTracking()
                .Where(x => x.Code == code && x.ReportDate.Month == 12).OrderByDescending(x => x.ReportDate).FirstOrDefaultAsync(ct);
            var opinion = bsAnnual?.AuditOpinion;
            m.AuditOpinionOk = string.IsNullOrEmpty(opinion) ? null : (opinion.Contains("标准无保留") ? 1 : 0);
        }

        var cf = await _db.CashFlows.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Code == code && x.ReportDate.Month == 12, x => x.ReportDate);
        if (cf != null)
        {
            m.OcfYi = cf.NetCashOperate / 1e8;
            m.FcfYi = Math.Round(((cf.NetCashOperate ?? 0) - (cf.Capex ?? 0)) / 1e8, 1);
            var np = annuals.FirstOrDefault(x => x.ReportDate == cf.ReportDate)?.NetProfit;
            if (np > 0) m.OcfVsProfit = Math.Round((cf.NetCashOperate ?? 0) / np!.Value, 2);
        }

        var divs = await _db.Dividends.AsNoTracking().Where(x => x.Code == code).ToListAsync(ct);
        var implemented = divs.Where(x => x.ExDividendDate != null && x.PretaxPer10Shares > 0).ToList();
        var years = implemented.Select(x => x.ExDividendDate!.Value.Year).Distinct().OrderBy(x => x).ToList();
        if (years.Count > 0)
        {
            int cont = 0;
            for (int y = DateTime.Today.Year; y >= years.First(); y--)
            {
                if (years.Contains(y)) cont++;
                else if (y < DateTime.Today.Year) break;
            }
            m.ContinuousDividendYears = cont;
        }
        var summary = await _db.BonusFinancingSummaries.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code, ct);
        m.DividendFinancingRatio = summary?.DividendFinancingRatio;
        if (summary?.CumulativeFinancing == null) m.DividendFinancingRatio = null;

        var valState = await _valuation.GetStateAsync(code, null, ct);
        m.PeTtm = valState.CurrentPe;
        m.PeStateScore = valState.PeState switch
        {
            "严重低估" => 0, "低估" => 1, "偏低" => 2, "合理" => 2, "偏高" => 3, "高估" => 4,
            "亏损或微利" => 3, _ => -1,
        };
        m.PsTtm = valState.CurrentPs;
        if (valState.CurrentPrice > 0 && valState.Bps > 0) m.PriceOverBps = Math.Round(valState.CurrentPrice.Value / valState.Bps!.Value, 2);

        var dy = await _valuation.GetDividendYieldAsync(code, ct);
        m.YieldTtm = dy.YieldTtm;

        return m;
    }

    private static (string Status, string? Detail) Evaluate(RuleDef rule, double? value, double threshold)
    {
        if (value == null) return ("nodata", null);
        return rule.Op switch
        {
            ">=" => value >= threshold ? ("pass", $"{value}{rule.Unit} ≥ {threshold}{rule.Unit}") : (rule.SoftRule || rule.WarnIfBelow ? "warn" : "fail", $"{value}{rule.Unit} < {threshold}{rule.Unit}"),
            ">" => value > threshold ? ("pass", $"{value}{rule.Unit} > {threshold}{rule.Unit}") : (rule.SoftRule || rule.WarnIfBelow ? "warn" : "fail", $"{value}{rule.Unit} ≤ {threshold}{rule.Unit}"),
            "<" => value < threshold ? ("pass", $"{value}{rule.Unit} < {threshold}{rule.Unit}") : (rule.SoftRule || rule.WarnIfBelow ? "warn" : "fail", $"{value}{rule.Unit} ≥ {threshold}{rule.Unit}"),
            "<=" => value <= threshold ? ("pass", $"{value}{rule.Unit} ≤ {threshold}{rule.Unit}") : (rule.SoftRule || rule.WarnIfBelow ? "warn" : "fail", $"{value}{rule.Unit} > {threshold}{rule.Unit}"),
            "==" => Math.Abs(value.Value - threshold) < 0.01 ? ("pass", $"值为 {value}") : ("fail", $"值为 {value}"),
            _ => ("nodata", null),
        };
    }

    /// <summary>生成体检报告</summary>
    public async Task<HealthReportDto> RunAsync(string code, CancellationToken ct = default)
    {
        var (calcRules, manualRules) = await LoadRulesAsync();
        var stock = await _db.Stocks.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code, ct)
            ?? throw new InvalidOperationException("股票不存在");
        var m = await ComputeMetricsAsync(code, ct);
        var settings = await _settings.GetAllAsync();

        double ResolveThreshold(RuleDef r)
        {
            if (r.ThresholdByCategory != null)
            {
                var key = r.ThresholdByCategory.GetValueOrDefault(stock.Category);
                if (key != null && settings.TryGetValue(key, out var v) && double.TryParse(v, out var dv)) return dv;
                if (r.ThresholdByCategory.TryGetValue("默认", out var k2) && settings.TryGetValue(k2, out var v2) && double.TryParse(v2, out var dv2)) return dv2;
                return 0;
            }
            if (r.Threshold == null) return 0;
            if (settings.TryGetValue(r.Threshold, out var sv) && double.TryParse(sv, out var sdv)) return sdv;
            return double.TryParse(r.Threshold, out var d) ? d : 0;
        }

        double? GetMetric(RuleDef r) => r.Metric switch
        {
            "listed_years" => m.ListedYears,
            "latest_profit_yi" => m.LatestProfitYi,
            "revenue_growth_5y" => m.RevenueGrowth5y,
            "roe_latest" => m.RoeLatest,
            "cash_vs_shortdebt_ratio" => m.CashVsShortDebt,
            "cash_vs_receivable_ratio" => m.CashVsReceivable,
            "ocf_vs_profit_ratio" => m.OcfVsProfit,
            "fcf_yi" => m.FcfYi,
            "goodwill_to_equity" => m.GoodwillToEquity,
            "audit_opinion_ok" => m.AuditOpinionOk,
            "continuous_dividend_years" => m.ContinuousDividendYears,
            "dividend_financing_ratio" => m.DividendFinancingRatio,
            "pe_state_score" => m.PeStateScore,
            "ps_ttm" => m.PsTtm,
            "yield_ttm" => m.YieldTtm,
            "price_over_bps" => m.PriceOverBps,
            _ => null,
        };

        var results = new List<RuleResultDto>();
        int pass = 0, warn = 0, fail = 0, manual = 0, coreTotal = 0, corePass = 0;

        foreach (var r in calcRules)
        {
            var value = GetMetric(r);
            string status; string? detail;
            if (value == null && r.ManualIfMissing)
            {
                status = "manual";
                detail = "缺少数据，需人工核查（规则手册出处有原文方法）";
            }
            else (status, detail) = Evaluate(r, value, ResolveThreshold(r));

            // ROE 低于门槛按 warn 处理的规则（WarnIfBelow）
            if (r.WarnIfBelow && status == "fail") status = "warn";
            // 数据不足时核心规则不判死刑
            if (status == "nodata") detail = "数据不足，暂不评分";

            results.Add(new RuleResultDto(r.Id, r.Category, r.Priority, "calc", r.Title, status, detail, r.Source, r.FailHint));
            switch (status)
            {
                case "pass": pass++; if (r.Priority == "core") { coreTotal++; corePass++; } break;
                case "warn": warn++; if (r.Priority == "core") coreTotal++; break;
                case "fail": fail++; if (r.Priority == "core") coreTotal++; break;
                case "manual": manual++; break;
            }
        }

        foreach (var r in manualRules)
        {
            results.Add(new RuleResultDto(r.Id, r.Category, r.Priority, "manual", r.Title, "manual", "人工判断项", r.Source, null));
            manual++;
        }

        double? coreScore = coreTotal > 0 ? Math.Round(corePass * 100.0 / coreTotal, 0) : null;
        string verdict;
        if (fail == 0 && warn == 0 && coreScore == 100) verdict = "核心规则全过，可进入估值与检查清单环节";
        else if (fail == 0 && warn <= 2) verdict = "基本过关，注意黄灯项";
        else if (fail == 0) verdict = "黄灯较多，按手册口径先排查风险点再谈买入";
        else if (fail <= 1) verdict = "存在红灯项，按手册口径应先排查再决定";
        else verdict = "红灯较多 —— 按方法论：排除法，先淘汰再谈估值";

        return new HealthReportDto
        {
            Code = code, Name = stock.Name, Category = stock.Category,
            PassCount = pass, WarnCount = warn, FailCount = fail, ManualCount = manual,
            CoreScore = coreScore, Verdict = verdict, Results = results,
        };
    }
}

/// <summary>FirstOrDefault 扩展（按排序取一条）</summary>
public static class QueryableExtensions
{
    public static Task<T?> FirstOrDefaultAsync<T>(this IQueryable<T> query, System.Linq.Expressions.Expression<Func<T, bool>> predicate,
        System.Linq.Expressions.Expression<Func<T, object>> order, CancellationToken ct = default) where T : class
        => query.Where(predicate).OrderByDescending(order).FirstOrDefaultAsync(ct);
}
