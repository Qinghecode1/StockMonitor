using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockMonitor.Api.Data;
using StockMonitor.Api.Entities;

namespace StockMonitor.Api.Services;

// ———————————————————— DTO ————————————————————

public record MarketWaterDto
{
    public string IndexCode { get; set; } = "";
    public string IndexName { get; set; } = "";
    public double? CurrentPe { get; set; }
    public double? Mean { get; set; }
    public double? Std { get; set; }
    public double? Lower1 { get; set; }
    public double? Upper1 { get; set; }
    public string? State { get; set; }          // 低估 / 偏低 / 合理 / 偏高 / 高估
    /// <summary>仓位建议（市场择时-01：低估满仓、均值70%、高估降至50%以下）</summary>
    public string? PositionHint { get; set; }
    public double? Percentile { get; set; }
    public int WindowYears { get; set; }
    public List<IndexPePoint> Points { get; set; } = new();
}

public record IndexPePoint(string Date, double Pe, double? Close);

/// <summary>单个指数同步结果</summary>
public record IndexSyncResult(string Code, string Name, int Added, string? Error);

/// <summary>后台同步进度</summary>
public record SyncStatusDto(bool Running, DateTime? StartedAt, DateTime? FinishedAt, List<IndexSyncResult>? Results);

// ———————————————————— 服务 ————————————————————

/// <summary>市场水温：指数 PE 8 年均值 ±1σ（市场择时-01，用中证指数官网数据）</summary>
public class MarketService
{
    private readonly AppDbContext _db;
    private readonly SettingsService _settings;
    private readonly StockMonitor.Api.Adapters.IDataSourceAdapter _adapter;
    private readonly IServiceScopeFactory _scopeFactory;

    public MarketService(AppDbContext db, SettingsService settings,
        StockMonitor.Api.Adapters.IDataSourceAdapter adapter, IServiceScopeFactory scopeFactory)
    {
        _db = db; _settings = settings; _adapter = adapter; _scopeFactory = scopeFactory;
    }

    // ———————— 后台同步作业状态（静态：跨请求共享；任务跑在独立 scope 里，请求结束后仍继续） ————————
    private static readonly object SyncLock = new();
    private static bool _syncRunning;
    private static DateTime? _syncStartedAt;
    private static DateTime? _syncFinishedAt;
    private static List<IndexSyncResult>? _syncResults;

    /// <summary>支持的水温指数清单（均为中证/上证系列，中证官网一处数据源；2026-12 实测均有每日 PE）</summary>
    private static readonly Dictionary<string, string> IndexNames = new()
    {
        ["000300"] = "沪深300",
        ["000510"] = "中证A500",
        ["000905"] = "中证500",
        ["000852"] = "中证1000",
        ["000922"] = "中证红利",
        ["000016"] = "上证50",
        ["H30533"] = "中概互联网50",
    };

    /// <summary>同步指数数据（近 N 年，默认 8）</summary>
    public async Task<int> SyncIndexAsync(string? indexCode = null, int years = 8, CancellationToken ct = default)
    {
        var code = indexCode ?? await _settings.GetAsync("market.index_code");
        // 增量：已有数据只追缺口；无数据才全量回补 8 年
        // 注意：中证接口对 endDate 不可靠、可能返回缺口之前的历史数据，因此
        //   ① existing 必须按全量日期去重（不能只看缺口之后，否则历史重叠行触发唯一索引冲突）
        //   ② 返回数据按 [from, Today] 过滤 + 批内 DistinctBy 兜底
        var last = await _db.MarketIndexRecords.Where(x => x.IndexCode == code).MaxAsync(x => (DateTime?)x.TradeDate, ct);
        var from = last == null ? DateTime.Today.AddYears(-years) : last.Value.AddDays(1);
        if (from > DateTime.Today) return 0;
        var today = DateTime.Today;
        var rows = (await _adapter.GetIndexHistoryAsync(code, from, ct))
            .Where(x => x.TradeDate >= from && x.TradeDate <= today)
            .DistinctBy(x => x.TradeDate)
            .ToList();
        var existing = (await _db.MarketIndexRecords.Where(x => x.IndexCode == code).Select(x => x.TradeDate).ToListAsync(ct)).ToHashSet();
        var newRows = rows.Where(x => !existing.Contains(x.TradeDate)).ToList();
        _db.MarketIndexRecords.AddRange(newRows);
        await _db.SaveChangesAsync(ct);
        return newRows.Count;
    }

    /// <summary>
    /// 启动后台全量同步（fire-and-forget）。
    /// 中证官网对突发请求封 IP：遇 403 自动静默等待 12 分钟再试（每指数最多 3 次，总时长上限 2 小时），
    /// 期间不发任何请求 —— 人工反复点击反而会让 WAF 延长封禁，故改为一键后台磨完。
    /// </summary>
    public (bool Started, string Message) StartSyncAllBackground(int years = 8)
    {
        lock (SyncLock)
        {
            if (_syncRunning) return (false, "已有同步任务在后台进行中，等它跑完即可");
            _syncRunning = true;
            _syncStartedAt = DateTime.Now;
            _syncFinishedAt = null;
            _syncResults = null;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                // 独立 scope：请求结束后 DbContext 已释放，后台任务用自己的
                using var scope = _scopeFactory.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<MarketService>();
                await svc.RunSyncAllAsync(years);
            }
            catch { /* 后台任务异常不外抛，结果已记入快照 */ }
            finally
            {
                lock (SyncLock) { _syncRunning = false; _syncFinishedAt = DateTime.Now; }
            }
        });
        return (true, "后台同步已启动：遇限流会自动等待重试（最长 2 小时），无需反复点击，此页停留即可看到进度");
    }

    /// <summary>后台同步主体：逐指数执行，403 静默等待重试</summary>
    internal async Task RunSyncAllAsync(int years)
    {
        var deadline = DateTime.Now.AddHours(2);
        var results = new List<IndexSyncResult>();
        foreach (var code in IndexNames.Keys)
        {
            if (DateTime.Now > deadline)
            {
                results.Add(new IndexSyncResult(code, IndexNames[code], 0, "同步总时长超限仍未完成，过几小时再点一次同步即可续传"));
                _syncResults = results.ToList();
                continue;
            }
            var attempt = 0;
            while (true)
            {
                attempt++;
                try
                {
                    var n = await SyncIndexAsync(code, years);
                    results.Add(new IndexSyncResult(code, IndexNames[code], n, null));
                    break;
                }
                catch (Exception ex)
                {
                    var baseMsg = ex.GetBaseException().Message;   // 穿透 DbUpdateException 等包装，直接暴露真实原因
                    var is403 = baseMsg.Contains("403") || (ex.Message?.Contains("403") ?? false);
                    if (is403 && attempt < 3 && DateTime.Now.AddMinutes(12) <= deadline)
                    {
                        await Task.Delay(TimeSpan.FromMinutes(12));   // 静默等待：期间零请求，不喂 WAF
                        continue;
                    }
                    results.Add(new IndexSyncResult(code, IndexNames[code], 0,
                        is403 ? "中证官网限流(403)，等待重试后仍未解除；过几小时再点一次同步即可续传" : baseMsg));
                    break;
                }
            }
            _syncResults = results.ToList();   // 渐进快照，前端轮询显示进度
            await Task.Delay(2000);            // 指数间留间隔
        }
    }

    /// <summary>后台同步进度</summary>
    public SyncStatusDto GetSyncStatus() => new(_syncRunning, _syncStartedAt, _syncFinishedAt, _syncResults);

    public async Task<MarketWaterDto> GetWaterAsync(string? index = null, int? windowYears = null, CancellationToken ct = default)
    {
        var code = index ?? await _settings.GetAsync("market.index_code");
        var years = windowYears ?? await _settings.GetIntAsync("valuation.window_years", 8);
        var dto = new MarketWaterDto
        {
            IndexCode = code,
            IndexName = IndexNames.GetValueOrDefault(code, code),
            WindowYears = years,
        };
        if (!IndexNames.ContainsKey(code)) { dto.State = "未知指数"; return dto; }
        var from = DateTime.Today.AddYears(-years);
        var rows = await _db.MarketIndexRecords.AsNoTracking()
            .Where(x => x.IndexCode == code && x.TradeDate >= from && x.Pe > 0)
            .OrderBy(x => x.TradeDate).ToListAsync(ct);
        if (rows.Count < 100)
        {
            dto.State = "数据不足（先同步指数数据）";
            return dto;
        }

        var pes = rows.Select(x => x.Pe!.Value).ToList();
        var mean = pes.Average();
        var std = Math.Sqrt(pes.Sum(x => Math.Pow(x - mean, 2)) / (pes.Count - 1));
        var current = pes[^1];
        dto.CurrentPe = Math.Round(current, 2);
        dto.Mean = Math.Round(mean, 2);
        dto.Std = Math.Round(std, 2);
        dto.Lower1 = Math.Round(mean - std, 2);
        dto.Upper1 = Math.Round(mean + std, 2);
        dto.Percentile = Math.Round((double)pes.Count(p => p < current) * 100 / pes.Count, 1);
        dto.State = current switch
        {
            var v when v <= mean - std => "低估",
            var v when v <= mean => "偏低",
            var v when v <= mean + std => "合理",
            var v when v <= mean + 2 * std => "偏高",
            _ => "高估",
        };
        dto.PositionHint = dto.State switch
        {
            "低估" => "尽量满仓（仓位 80%+）",
            "偏低" => "仓位 70% 左右，保留补仓资金",
            "合理" => "仓位 70% 上下，不追高不恐慌",
            "偏高" => "开始分批止盈，仓位降至 50% 以下",
            "高估" => "大幅减仓（仓位 <30%），不赚最后一块铜板",
            _ => null,
        };
        dto.Points = rows.Select(x => new IndexPePoint(x.TradeDate.ToString("yyyy-MM-dd"), x.Pe!.Value, x.Close)).ToList();
        return dto;
    }
}
