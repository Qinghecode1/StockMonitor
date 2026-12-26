using Microsoft.AspNetCore.Mvc;
using StockMonitor.Api.Services;

namespace StockMonitor.Api.Controllers;

/// <summary>市场水温 + 监控中心 + 设置</summary>
[ApiController]
[Route("api/market")]
public class MarketController : ControllerBase
{
    private readonly MarketService _market;
    public MarketController(MarketService market) { _market = market; }

    /// <summary>市场水温（index 省略时用设置里的默认指数）</summary>
    [HttpGet("water")]
    public async Task<ActionResult<MarketWaterDto>> Water([FromQuery] string? index = null, [FromQuery] int? years = null, CancellationToken ct = default)
        => await _market.GetWaterAsync(index, years, ct);

    /// <summary>启动后台全量同步（遇限流自动等待重试，无需反复点击；进度查 sync/status）</summary>
    [HttpPost("sync")]
    public IActionResult Sync([FromQuery] int years = 8)
    {
        var (started, message) = _market.StartSyncAllBackground(years);
        return Ok(new { started, message });
    }

    /// <summary>后台同步进度查询</summary>
    [HttpGet("sync/status")]
    public ActionResult<SyncStatusDto> SyncStatus() => _market.GetSyncStatus();
}

[ApiController]
[Route("api/monitor")]
public class MonitorController : ControllerBase
{
    private readonly MonitorService _monitor;
    public MonitorController(MonitorService monitor) { _monitor = monitor; }

    [HttpGet]
    public async Task<ActionResult<MonitorDto>> Get(CancellationToken ct)
        => await _monitor.GetAsync(ct);
}

[ApiController]
[Route("api/settings")]
public class SettingsController : ControllerBase
{
    private readonly SettingsService _settings;
    public SettingsController(SettingsService settings) { _settings = settings; }

    [HttpGet]
    public async Task<ActionResult<Dictionary<string, string>>> Get(CancellationToken ct)
        => await _settings.GetAllAsync();

    [HttpPost]
    public async Task<IActionResult> Set([FromBody] Dictionary<string, string> values, CancellationToken ct)
    {
        await _settings.SetAsync(values);
        return Ok(await _settings.GetAllAsync());
    }
}
