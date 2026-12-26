using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockMonitor.Api.Services;

namespace StockMonitor.Api.Controllers;

/// <summary>个股分析（业绩/利润/分红/资产负债/估值 五大基础模块）</summary>
[ApiController]
[Route("api/stock/{code}")]
public class AnalysisController : ControllerBase
{
    private readonly AnalysisService _analysis;
    private readonly ValuationService _valuation;
    private readonly RuleEngineService _rules;
    private readonly ChecklistService _checklist;
    private readonly Data.AppDbContext _db;

    public AnalysisController(AnalysisService analysis, ValuationService valuation,
        RuleEngineService rules, ChecklistService checklist, Data.AppDbContext db)
    {
        _analysis = analysis; _valuation = valuation; _rules = rules; _checklist = checklist; _db = db;
    }

    /// <summary>个股基本信息</summary>
    [HttpGet("info")]
    public async Task<IActionResult> Info(string code, CancellationToken ct)
    {
        var stock = await _db.Stocks.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code, ct);
        if (stock == null) return NotFound();
        var syncStates = await _db.SyncStates.AsNoTracking().Where(x => x.Code == code).ToListAsync(ct);
        return Ok(new { stock, syncStates });
    }

    /// <summary>业绩趋势：年度序列 + 近12期报告（含单季同比）</summary>
    [HttpGet("performance")]
    public async Task<IActionResult> Performance(string code, [FromQuery] int years = 11, CancellationToken ct = default)
        => Ok(new
        {
            annual = await _analysis.GetAnnualSeriesAsync(code, years, ct),
            quarterly = await _analysis.GetQuarterlySeriesAsync(code, 12, ct),
        });

    /// <summary>每日收盘价序列（业绩趋势图叠加股价用；fq: none 不复权 / qfq 前复权）</summary>
    [HttpGet("price-daily")]
    public async Task<IActionResult> PriceDaily(string code, [FromQuery] string fq = "none", CancellationToken ct = default)
        => Ok(await _analysis.GetDailyPriceAsync(code, fq, ct));

    /// <summary>利润趋势（与业绩同源，前端拆图展示）</summary>
    [HttpGet("profit")]
    public async Task<IActionResult> Profit(string code, [FromQuery] int years = 11, CancellationToken ct = default)
        => Ok(new
        {
            annual = await _analysis.GetAnnualSeriesAsync(code, years, ct),
            quarterly = await _analysis.GetQuarterlySeriesAsync(code, 12, ct),
        });

    /// <summary>资产负债表分析（排雷三件套）</summary>
    [HttpGet("balance")]
    public async Task<IActionResult> Balance(string code, [FromQuery] int periods = 12, CancellationToken ct = default)
        => Ok(await _analysis.GetBalanceAnalysisAsync(code, periods, ct));

    /// <summary>分红分析</summary>
    [HttpGet("dividend")]
    public async Task<IActionResult> Dividend(string code, CancellationToken ct = default)
        => Ok(await _analysis.GetDividendAnalysisAsync(code, ct));

    /// <summary>估值分析（通道 + 市值业绩 + PE-增速 + DCF + 股息率）</summary>
    [HttpGet("valuation")]
    public async Task<IActionResult> Valuation(string code, [FromQuery] int? years = null, CancellationToken ct = default)
        => Ok(new
        {
            state = await _valuation.GetStateAsync(code, years, ct),
            mcProfit = await _valuation.GetMarketCapVsProfitAsync(code, ct: ct),
            peGrowth = await _valuation.GetPeGrowthAsync(code, ct),
            dividendYield = await _valuation.GetDividendYieldAsync(code, ct),
            dcf = await _valuation.GetDcfAsync(code, ct: ct),
        });

    /// <summary>估值通道图数据（metric: pe / pb / ps）</summary>
    [HttpGet("valuation/chart")]
    public async Task<IActionResult> ValuationChart(string code, [FromQuery] string metric = "pe", [FromQuery] int? years = null, CancellationToken ct = default)
        => Ok(await _valuation.GetPeChartAsync(code, years, metric, ct));

    /// <summary>入池体检报告</summary>
    [HttpGet("health")]
    public async Task<IActionResult> Health(string code, CancellationToken ct = default)
        => Ok(await _rules.RunAsync(code, ct));

    /// <summary>检查清单</summary>
    [HttpGet("checklist")]
    public async Task<IActionResult> Checklist(string code, CancellationToken ct = default)
        => Ok(await _checklist.GetAsync(code, ct));

    /// <summary>保存检查清单</summary>
    [HttpPost("checklist")]
    public async Task<IActionResult> SaveChecklist(string code, [FromBody] Dictionary<string, string?> values, CancellationToken ct = default)
    {
        await _checklist.SaveAsync(code, values, ct);
        return Ok(await _checklist.GetAsync(code, ct));
    }
}
