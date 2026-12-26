using Microsoft.AspNetCore.Mvc;
using StockMonitor.Api.Adapters;
using StockMonitor.Api.Entities;
using StockMonitor.Api.Services;

namespace StockMonitor.Api.Controllers;

/// <summary>股池管理</summary>
[ApiController]
[Route("api/pool")]
public class PoolController : ControllerBase
{
    private readonly PoolService _pool;
    private readonly DataSyncService _sync;
    private readonly RuleEngineService _rules;

    public PoolController(PoolService pool, DataSyncService sync, RuleEngineService rules)
    {
        _pool = pool; _sync = sync; _rules = rules;
    }

    /// <summary>股池总览（含最新估值、最新年报、同步时间）</summary>
    [HttpGet]
    public async Task<ActionResult<List<PoolOverviewItem>>> GetAll(CancellationToken ct)
        => await _pool.GetOverviewAsync(ct);

    /// <summary>搜索股票（添加股池时用）</summary>
    [HttpGet("search")]
    public async Task<ActionResult<List<SearchResult>>> Search(string keyword, CancellationToken ct)
        => await _pool.SearchAsync(keyword, ct);

    /// <summary>添加到股池并立即同步</summary>
    [HttpPost("add")]
    public async Task<ActionResult<Stock>> Add([FromBody] AddStockRequest req, CancellationToken ct)
    {
        var stock = await _pool.AddAsync(req.Code, req.Name, req.Secucode, req.Market, req.Category, req.Tags, true, ct);
        return Ok(stock);
    }

    /// <summary>从股池移除（级联删除数据）</summary>
    [HttpDelete("{code}")]
    public async Task<IActionResult> Remove(string code, CancellationToken ct)
        => await _pool.RemoveAsync(code, ct) ? Ok() : NotFound();

    /// <summary>更新分类/标签/备注</summary>
    [HttpPut("{code}")]
    public async Task<IActionResult> Update(string code, [FromBody] UpdateStockRequest req, CancellationToken ct)
    {
        var stock = await _pool.UpdateAsync(code, req.Category, req.Tags, req.Note, ct);
        return stock == null ? NotFound() : Ok(stock);
    }

    /// <summary>同步单只股票</summary>
    [HttpPost("{code}/sync")]
    public async Task<ActionResult<SyncResult>> Sync(string code, [FromQuery] bool force = false, CancellationToken ct = default)
    {
        try { return await _sync.SyncStockAsync(code, force, ct); }
        catch (Exception ex) { return BadRequest(new { error = ex.Message }); }
    }

    /// <summary>同步整个股池</summary>
    [HttpPost("sync-all")]
    public async Task<ActionResult<List<SyncResult>>> SyncAll([FromQuery] bool force = false, CancellationToken ct = default)
        => await _sync.SyncPoolAsync((await _pool.GetAllAsync(ct)).Select(x => x.Code), force, ct);

    /// <summary>股池快照体检（全部股票跑规则引擎，输出核心分）</summary>
    [HttpGet("health")]
    public async Task<ActionResult<List<HealthBrief>>> PoolHealth(CancellationToken ct)
    {
        var stocks = await _pool.GetAllAsync(ct);
        var list = new List<HealthBrief>();
        foreach (var s in stocks)
        {
            try
            {
                var r = await _rules.RunAsync(s.Code, ct);
                list.Add(new HealthBrief(s.Code, s.Name, s.Category, r.CoreScore, r.FailCount, r.WarnCount, r.Verdict));
            }
            catch (Exception ex)
            {
                list.Add(new HealthBrief(s.Code, s.Name, s.Category, null, null, null, $"体检失败: {ex.Message}"));
            }
        }
        return list;
    }
}

public record AddStockRequest(string Code, string Name, string Secucode, string Market, string? Category, string? Tags);
public record UpdateStockRequest(string? Category, string? Tags, string? Note);
public record HealthBrief(string Code, string Name, string Category, double? CoreScore, int? FailCount, int? WarnCount, string? Verdict);
