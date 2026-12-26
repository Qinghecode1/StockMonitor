using System.Text.Json;
using StockMonitor.Api.Entities;

namespace StockMonitor.Api.Adapters;

/// <summary>
/// 东方财富公开接口适配器（免 token）。全部为非官方接口，字段变动风险由 DataSyncService 捕获。
/// 已验证接口清单（2026-12）：
///   searchapi 股票搜索 / RPT_F10_BASIC_ORGINFO 公司概况 / RPT_F10_FINANCE_MAINFINADATA 主要指标
///   RPT_F10_FINANCE_GBALANCE 资产负债 / RPT_F10_FINANCE_GCASHFLOW 现金流 / RPT_SHAREBONUS_DET 分红
///   PC_HSF10 BonusFinancing 分红融资汇总 / RPT_VALUEANALYSIS_DET 每日估值 / 中证指数官网 index-perf
/// </summary>
public class EastmoneyAdapter : IDataSourceAdapter
{
    public string Name => "eastmoney";

    private readonly HttpClient _http;
    private static readonly SemaphoreSlim Gate = new(1, 1);   // 简单限速
    private const int DelayMs = 220;

    public EastmoneyAdapter(HttpClient http)
    {
        _http = http;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");
        _http.DefaultRequestHeaders.Referrer = new Uri("https://data.eastmoney.com/");
        _http.Timeout = TimeSpan.FromSeconds(20);
    }

    // ———————————————————— 基础请求 ————————————————————

    private async Task<JsonElement> GetDatacenterAsync(string reportName, string filter, int page, int pageSize,
        string? sortColumns = "REPORT_DATE", int sortType = -1, string host = "datacenter-web", CancellationToken ct = default)
    {
        var url = $"https://{host}.eastmoney.com/api/data/v1/get?reportName={reportName}&columns=ALL" +
                  $"&filter={Uri.EscapeDataString(filter)}&pageNumber={page}&pageSize={pageSize}" +
                  (sortColumns != null ? $"&sortColumns={sortColumns}&sortTypes={sortType}" : "") +
                  "&source=WEB&client=WEB";
        await Gate.WaitAsync(ct);
        try
        {
            // 东财偶发"服务器繁忙"（限流/报表条数限制），重试 2 次
            for (int attempt = 0; ; attempt++)
            {
                await Task.Delay(DelayMs, ct);
                try
                {
                    using var doc = JsonDocument.Parse(await _http.GetStringAsync(url, ct));
                    var root = doc.RootElement;
                    if (!root.TryGetProperty("result", out var result) || result.ValueKind == JsonValueKind.Null)
                    {
                        var msg = root.TryGetProperty("message", out var m) ? m.GetString() : null;
                        if (attempt < 2 && msg != null && msg.Contains("繁忙")) { await Task.Delay(700 * (attempt + 1), ct); continue; }
                        throw new InvalidOperationException($"东财接口无数据: {reportName} {msg}");
                    }
                    return result.Clone();
                }
                catch (InvalidOperationException) when (attempt >= 2) { throw; }
                catch (Exception ex) when (attempt < 2 && !(ex is OperationCanceledException))
                { await Task.Delay(700 * (attempt + 1), ct); }
            }
        }
        finally { Gate.Release(); }
    }

    private async Task<JsonElement> GetJsonAsync(string url, string? referer = null, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            await Task.Delay(DelayMs, ct);
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (referer != null) req.Headers.Referrer = new Uri(referer);
            var resp = await _http.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            return doc.RootElement.Clone();
        }
        finally { Gate.Release(); }
    }

    // ———————————————————— 搜索 ————————————————————

    public async Task<List<SearchResult>> SearchAsync(string keyword, CancellationToken ct = default)
    {
        var url = "https://searchapi.eastmoney.com/api/suggest/get?input=" + Uri.EscapeDataString(keyword) +
                  "&type=14&token=D43BF722C8E33BDC906FB84D85E326E8&count=10";
        var root = await GetJsonAsync(url, "https://www.eastmoney.com/", ct);
        var list = new List<SearchResult>();
        if (root.TryGetProperty("QuotationCodeTable", out var qt) && qt.TryGetProperty("Data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in data.EnumerateArray())
            {
                var code = J.Str(item, "Code") ?? "";
                var name = J.Str(item, "Name") ?? "";
                var quoteId = J.Str(item, "QuoteID") ?? "";      // 形如 1.600519
                var mkt = quoteId.Split('.').FirstOrDefault() ?? "0";
                var isBj = code.StartsWith('8') || code.StartsWith('4') || code.StartsWith("92");
                var market = mkt switch { "1" => "SH", "0" => "SZ", _ => isBj ? "BJ" : "SZ" };
                if (code.Length == 6 && (code.StartsWith('6') || code.StartsWith('0') || code.StartsWith('3') || code.StartsWith('8') || code.StartsWith('4') || code.StartsWith('9')))
                    list.Add(new SearchResult(code, name, $"{code}.{market}", market, J.Str(item, "SecurityTypeName") ?? ""));
            }
        }
        return list;
    }

    // ———————————————————— 公司概况 ————————————————————

    public async Task<OrgInfo?> GetOrgInfoAsync(string secucode, CancellationToken ct = default)
    {
        var result = await GetDatacenterAsync("RPT_F10_BASIC_ORGINFO", $"(SECUCODE=\"{secucode}\")", 1, 1, null, ct: ct);
        if (result.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0)
        {
            var o = data[0];
            return new OrgInfo(secucode, J.Str(o, "ORG_NAME"), J.Str(o, "EM2016"), J.Dt(o, "LISTING_DATE"), J.Dt(o, "FOUND_DATE"), null);
        }
        return null;
    }

    // ———————————————————— 主要财务指标 ————————————————————

    public async Task<List<PerformanceRecord>> GetPerformancesAsync(string secucode, CancellationToken ct = default)
    {
        var rows = new List<JsonElement>();
        int page = 1;
        while (true)
        {
            var result = await GetDatacenterAsync("RPT_F10_FINANCE_MAINFINADATA", $"(SECUCODE=\"{secucode}\")", page, 50, "REPORT_DATE", -1, ct: ct);
            if (!result.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0) break;
            rows.AddRange(data.EnumerateArray().Select(x => x.Clone()));
            var pages = result.TryGetProperty("pages", out var p) ? p.GetInt32() : 1;
            if (page >= pages) break;
            page++;
        }

        var list = new List<PerformanceRecord>();
        var seen = new HashSet<DateTime>();
        foreach (var o in rows) // 已按报告期倒序，同报告期只取第一条（最新 UPDATE_DATE 版本）
        {
            var rd = J.Dt(o, "REPORT_DATE");
            if (rd == null || !seen.Add(rd.Value)) continue;
            list.Add(new PerformanceRecord
            {
                Code = secucode.Split('.')[0],
                ReportDate = rd.Value,
                ReportType = J.Str(o, "REPORT_TYPE") ?? "",
                ReportDateName = J.Str(o, "REPORT_DATE_NAME") ?? "",
                NoticeDate = J.Dt(o, "NOTICE_DATE"),
                Revenue = J.D(o, "TOTALOPERATEREVE"),
                RevenueYoY = J.D(o, "TOTALOPERATEREVETZ"),
                NetProfit = J.D(o, "PARENTNETPROFIT"),
                NetProfitYoY = J.D(o, "PARENTNETPROFITTZ"),
                DeductProfit = J.D(o, "KCFJCXSYJLR"),
                DeductProfitYoY = J.D(o, "KCFJCXSYJLRTZ"),
                GrossMargin = J.D(o, "XSMLL"),
                NetMargin = J.D(o, "XSJLL"),
                Roe = J.D(o, "ROEJQ"),
                RoeDeduct = J.D(o, "ROEKCJQ"),
                DebtRatio = J.D(o, "ZCFZL"),
                Roic = J.D(o, "ROIC"),
                Eps = J.D(o, "EPSJB"),
                Bps = J.D(o, "BPS"),
                OcfPerShare = J.D(o, "MGJYXJJE"),
                QRevenueYoY = J.D(o, "DJD_TOI_YOY"),
                QProfitYoY = J.D(o, "DJD_DPNP_YOY"),
                QDeductYoY = J.D(o, "DJD_DEDUCTDPNP_YOY"),
                QRevenueQoQ = J.D(o, "DJD_TOI_QOQ"),
                QProfitQoQ = J.D(o, "DJD_DPNP_QOQ"),
            });
        }
        return list;
    }

    // ———————————————————— 资产负债表 ————————————————————

    public async Task<List<BalanceSheet>> GetBalanceSheetsAsync(string secucode, CancellationToken ct = default)
    {
        var rows = new List<JsonElement>();
        int page = 1;
        while (true)
        {
            var result = await GetDatacenterAsync("RPT_F10_FINANCE_GBALANCE", $"(SECUCODE=\"{secucode}\")", page, 50, "REPORT_DATE", -1, ct: ct);
            if (!result.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0) break;
            rows.AddRange(data.EnumerateArray().Select(x => x.Clone()));
            var pages = result.TryGetProperty("pages", out var p) ? p.GetInt32() : 1;
            if (page >= pages) break;
            page++;
        }

        var list = new List<BalanceSheet>();
        var seen = new HashSet<DateTime>();
        foreach (var o in rows)
        {
            var rd = J.Dt(o, "REPORT_DATE");
            if (rd == null || !seen.Add(rd.Value)) continue;
            list.Add(new BalanceSheet
            {
                Code = secucode.Split('.')[0],
                ReportDate = rd.Value,
                ReportType = J.Str(o, "REPORT_TYPE") ?? "",
                NoticeDate = J.Dt(o, "NOTICE_DATE"),
                AuditOpinion = J.Str(o, "OPINION_TYPE"),
                MonetaryFunds = J.D(o, "MONETARYFUNDS"),
                TradeFinAsset = J.D(o, "TRADE_FINASSET"),
                NoteRece = J.D(o, "NOTE_RECE"),
                AccountsRece = J.D(o, "ACCOUNTS_RECE"),
                Prepayment = J.D(o, "PREPAYMENT"),
                OtherRece = J.D(o, "OTHER_RECE"),
                Inventory = J.D(o, "INVENTORY"),
                TotalCurrentAssets = J.D(o, "TOTAL_CURRENT_ASSETS"),
                FixedAsset = J.D(o, "FIXED_ASSET"),
                Cip = J.D(o, "CIP"),
                IntangibleAsset = J.D(o, "INTANGIBLE_ASSET"),
                Goodwill = J.D(o, "GOODWILL"),
                LongPrepaidExpense = J.D(o, "LONG_PREPAID_EXPENSE"),
                TotalAssets = J.D(o, "TOTAL_ASSETS"),
                ShortLoan = J.D(o, "SHORT_LOAN"),
                NotePayable = J.D(o, "NOTE_PAYABLE"),
                AccountsPayable = J.D(o, "ACCOUNTS_PAYABLE"),
                ContractLiab = J.D(o, "CONTRACT_LIAB"),
                StaffSalaryPayable = J.D(o, "STAFF_SALARY_PAYABLE"),
                TaxPayable = J.D(o, "TAX_PAYABLE"),
                OtherPayable = J.D(o, "OTHER_PAYABLE"),
                NoncurrentLiab1Year = J.D(o, "NONCURRENT_LIAB_1YEAR"),
                TotalCurrentLiab = J.D(o, "TOTAL_CURRENT_LIAB"),
                LongLoan = J.D(o, "LONG_LOAN"),
                BondPayable = J.D(o, "BOND_PAYABLE"),
                LeaseLiab = J.D(o, "LEASE_LIAB"),
                TotalNoncurrentLiab = J.D(o, "TOTAL_NONCURRENT_LIAB"),
                TotalLiabilities = J.D(o, "TOTAL_LIABILITIES"),
                ShareCapital = J.D(o, "SHARE_CAPITAL"),
                TotalParentEquity = J.D(o, "TOTAL_PARENT_EQUITY"),
                TotalEquity = J.D(o, "TOTAL_EQUITY"),
            });
        }
        return list;
    }

    // ———————————————————— 现金流量表 ————————————————————

    public async Task<List<CashFlowRecord>> GetCashFlowsAsync(string secucode, CancellationToken ct = default)
    {
        var rows = new List<JsonElement>();
        int page = 1;
        while (true)
        {
            var result = await GetDatacenterAsync("RPT_F10_FINANCE_GCASHFLOW", $"(SECUCODE=\"{secucode}\")", page, 50, "REPORT_DATE", -1, ct: ct);
            if (!result.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0) break;
            rows.AddRange(data.EnumerateArray().Select(x => x.Clone()));
            var pages = result.TryGetProperty("pages", out var p) ? p.GetInt32() : 1;
            if (page >= pages) break;
            page++;
        }

        var list = new List<CashFlowRecord>();
        var seen = new HashSet<DateTime>();
        foreach (var o in rows)
        {
            var rd = J.Dt(o, "REPORT_DATE");
            if (rd == null || !seen.Add(rd.Value)) continue;
            list.Add(new CashFlowRecord
            {
                Code = secucode.Split('.')[0],
                ReportDate = rd.Value,
                ReportType = J.Str(o, "REPORT_TYPE") ?? "",
                NoticeDate = J.Dt(o, "NOTICE_DATE"),
                NetCashOperate = J.D(o, "NETCASH_OPERATE"),
                Capex = J.D(o, "CONSTRUCT_LONG_ASSET"),
                NetCashInvest = J.D(o, "NETCASH_INVEST"),
                NetCashFinance = J.D(o, "NETCASH_FINANCE"),
                SalesServices = J.D(o, "SALES_SERVICES"),
                DividendPaid = J.D(o, "ASSIGN_DIVIDEND_PORFIT"),
            });
        }
        return list;
    }

    // ———————————————————— 分红 ————————————————————

    public async Task<List<DividendRecord>> GetDividendsAsync(string secucode, CancellationToken ct = default)
    {
        var code = secucode.Split('.')[0];
        var result = await GetDatacenterAsync("RPT_SHAREBONUS_DET", $"(SECURITY_CODE=\"{code}\")", 1, 500, "PLAN_NOTICE_DATE", -1, ct: ct);
        var list = new List<DividendRecord>();
        if (result.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            var seen = new HashSet<string>();
            foreach (var o in data.EnumerateArray())
            {
                var key = $"{J.Str(o, "PLAN_NOTICE_DATE")}|{J.Str(o, "IMPL_PLAN_PROFILE")}";
                if (!seen.Add(key)) continue;
                list.Add(new DividendRecord
                {
                    Code = code,
                    ReportDate = J.Dt(o, "REPORT_DATE"),
                    PlanNoticeDate = J.Dt(o, "PLAN_NOTICE_DATE"),
                    EquityRecordDate = J.Dt(o, "EQUITY_RECORD_DATE"),
                    ExDividendDate = J.Dt(o, "EX_DIVIDEND_DATE"),
                    PayCashDate = J.Dt(o, "PAY_CASH_DATE"),
                    Progress = J.Str(o, "ASSIGN_PROGRESS") ?? "",
                    ImplPlan = J.Str(o, "IMPL_PLAN_PROFILE") ?? "",
                    PretaxPer10Shares = J.D(o, "PRETAX_BONUS_RMB"),
                    TotalShares = J.L(o, "TOTAL_SHARES"),
                    Eps = J.D(o, "BASIC_EPS"),
                    BonusPer10Shares = (J.D(o, "BONUS_RATIO") ?? 0) + (J.D(o, "IT_RATIO") ?? 0) is var s && s != 0 ? s : null,
                });
            }
        }
        return list;
    }

    // ———————————————————— 分红融资汇总 ————————————————————

    public async Task<BonusFinancingFetch?> GetBonusFinancingAsync(string secucode, CancellationToken ct = default)
    {
        var code = secucode.Split('.')[0];
        var emCode = secucode.EndsWith(".SH") ? "SH" + code : secucode.EndsWith(".SZ") ? "SZ" + code : "BJ" + code;
        var url = $"https://emweb.securities.eastmoney.com/PC_HSF10/BonusFinancing/PageAjax?code={emCode}";
        var root = await GetJsonAsync(url, "https://emweb.securities.eastmoney.com/", ct);

        var years = new List<(int, double?, int, int, int)>();
        if (root.TryGetProperty("lnfhrz", out var lnfhrz) && lnfhrz.ValueKind == JsonValueKind.Array)
        {
            foreach (var o in lnfhrz.EnumerateArray())
            {
                var y = J.I(o, "STATISTICS_YEAR");
                if (y == null) continue;
                years.Add((y.Value, J.D(o, "TOTAL_DIVIDEND"), J.I(o, "IPO_NUM") ?? 0, J.I(o, "SEO_NUM") ?? 0, J.I(o, "ALLOTMENT_NUM") ?? 0));
            }
        }
        if (years.Count == 0) return null;

        // 累计融资：zfmx（增发）+ pgmx（配股）明细求和；接口无数据时返回 null，前端提示人工核查
        double? financing = null;
        string? note = null;
        double sum = 0; bool any = false;
        foreach (var seg in new[] { "zfmx", "pgmx" })
        {
            if (root.TryGetProperty(seg, out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var o in arr.EnumerateArray())
                {
                    var amt = J.D(o, "RAISE_FUND") ?? J.D(o, "FUND_RAISE") ?? J.D(o, "PLAN_RAISE_FUND") ?? J.D(o, "ACTUAL_RAISE_FUND");
                    if (amt.HasValue) { sum += amt.Value; any = true; }
                }
            }
        }
        if (any) { financing = sum; note = "累计融资 = 增发 + 配股 募资合计（不含 IPO 首发募资）"; }
        else note = "接口未返回融资明细，累计融资需人工核查（去东财 F10 分红融资页）";

        return new BonusFinancingFetch(years, financing, note);
    }

    // ———————————————————— 每日估值 ————————————————————

    public async Task<List<ValuationRecord>> GetValuationHistoryAsync(string secucode, DateTime fromDate, CancellationToken ct = default)
    {
        var code = secucode.Split('.')[0];
        var list = new List<ValuationRecord>();
        int page = 1;
        while (true)
        {
            var filter = $"(SECURITY_CODE=\"{code}\")(TRADE_DATE>='{fromDate:yyyy-MM-dd}')";
            var result = await GetDatacenterAsync("RPT_VALUEANALYSIS_DET", filter, page, 500, "TRADE_DATE", -1, ct: ct);
            if (!result.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0) break;
            foreach (var o in data.EnumerateArray())
            {
                var td = J.Dt(o, "TRADE_DATE");
                if (td == null) continue;
                list.Add(new ValuationRecord
                {
                    Code = code,
                    TradeDate = td.Value,
                    Close = J.D(o, "CLOSE_PRICE"),
                    TotalMarketCap = J.D(o, "TOTAL_MARKET_CAP"),
                    PeTtm = J.D(o, "PE_TTM"),
                    PeLar = J.D(o, "PE_LAR"),
                    Pb = J.D(o, "PB_MRQ"),
                    PsTtm = J.D(o, "PS_TTM"),
                    PcfTtm = J.D(o, "PCF_OCF_TTM"),
                });
            }
            var pages = result.TryGetProperty("pages", out var p) ? p.GetInt32() : 1;
            if (page >= pages) break;
            page++;
        }
        return list;
    }

    // ———————————————————— 日K收盘价（前复权叠加股价用） ————————————————————

    /// <summary>
    /// push2his 日K线（fqt: 0 不复权 / 1 前复权）。前复权价随每次分红送转整体重算，适合实时取用而非落库。
    /// klines 形如 "2024-01-02,9.50,9.61,9.70,9.45,成交量,成交额"（fields2: 日期,开,收,高,低,量）
    /// </summary>
    public async Task<List<(DateTime Date, double Close)>> GetDailyKlineAsync(string secucode, DateTime fromDate, int fq = 1, CancellationToken ct = default)
    {
        var code = secucode.Split('.')[0];
        var mkt = secucode.EndsWith(".SH") ? "1" : "0";   // 沪市 1，深市/北交 0
        var url = $"https://push2his.eastmoney.com/api/qt/stock/kline/get?secid={mkt}.{code}" +
                  $"&klt=101&fqt={fq}&beg={fromDate:yyyyMMdd}&end=20500101" +
                  "&fields1=f1,f2,f3,f4,f5,f6&fields2=f51,f52,f53,f54,f55,f56";
        var root = await GetJsonAsync(url, "https://quote.eastmoney.com/", ct);
        var list = new List<(DateTime, double)>();
        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty("klines", out var klines) && klines.ValueKind == JsonValueKind.Array)
        {
            foreach (var k in klines.EnumerateArray())
            {
                var parts = k.GetString()?.Split(',');
                if (parts == null || parts.Length < 3) continue;
                if (!DateTime.TryParseExact(parts[0], "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var d)) continue;
                if (!double.TryParse(parts[2], out var close)) continue;
                list.Add((d, close));
            }
        }
        return list;
    }

    // ———————————————————— 指数估值（中证官网） ————————————————————

    public async Task<List<MarketIndexRecord>> GetIndexHistoryAsync(string indexCode, DateTime fromDate, CancellationToken ct = default)
    {
        // 单请求优先：每指数 1 个请求，远低于官网限流阈值
        var list = await FetchIndexRangeAsync(indexCode, fromDate, ct);
        // 实测超大区间偶发返回空（接口行为不可靠）：需要回补历史但单请求为空时，退回按年切片（可重叠，由调用方去重）
        if (list.Count == 0 && (DateTime.Today - fromDate).TotalDays > 400)
        {
            for (var year = fromDate.Year; year <= DateTime.Today.Year; year++)
            {
                list.AddRange(await FetchIndexRangeAsync(indexCode, new DateTime(year, 1, 1), ct));
                if (year != DateTime.Today.Year) await Task.Delay(600, ct);   // 切片间隔防限流
            }
        }
        return list;
    }

    private async Task<List<MarketIndexRecord>> FetchIndexRangeAsync(string indexCode, DateTime start, CancellationToken ct = default)
    {
        var list = new List<MarketIndexRecord>();
        // 注意（2026-12 实测）：该接口对 endDate 的处理不可靠，可能返回 startDate→今天的大量数据且分页内容重叠，
        // 范围过滤与去重统一由调用方（MarketService.SyncIndexAsync）兜底
        var url = $"https://www.csindex.com.cn/csindex-home/perf/index-perf?indexCode={indexCode}" +
                  $"&startDate={start:yyyyMMdd}&endDate={DateTime.Today:yyyyMMdd}";
        var root = await GetJsonAsync(url, "https://www.csindex.com.cn/", ct);
        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var o in data.EnumerateArray())
            {
                var td = J.DtCompact(o, "tradeDate");
                if (td == null) continue;
                list.Add(new MarketIndexRecord
                {
                    IndexCode = indexCode,
                    TradeDate = td.Value,
                    Close = J.D(o, "close"),
                    Pe = J.D(o, "peg"),   // 中证接口里 peg 即滚动市盈率
                    DividendYield = J.D(o, "dividendYield1"),
                });
            }
        }
        return list;
    }
}
