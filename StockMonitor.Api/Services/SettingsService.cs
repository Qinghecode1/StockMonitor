using Microsoft.EntityFrameworkCore;
using StockMonitor.Api.Data;
using StockMonitor.Api.Entities;

namespace StockMonitor.Api.Services;

/// <summary>应用设置（DB 键值 + 默认值兜底）</summary>
public class SettingsService
{
    private readonly AppDbContext _db;
    private static readonly Dictionary<string, string> Defaults = new()
    {
        ["adapter"] = "eastmoney",            // eastmoney | tushare
        ["tushare_token"] = "",
        ["rule.roe_min"] = "15",              // ROE 门槛（%）
        ["rule.yield_min"] = "4",             // 股息率门槛（%，红利/配置类）
        ["rule.yield_min_blue"] = "3",        // 蓝筹股息率门槛（%）
        ["rule.ps_max"] = "10",               // 市销率红线
        ["rule.min_listed_years"] = "3",      // 最少上市年限
        ["valuation.window_years"] = "8",     // 正态分布法窗口（年）
        ["market.index_code"] = "000300",     // 市场水温指数
    };

    public SettingsService(AppDbContext db) { _db = db; }

    public async Task<Dictionary<string, string>> GetAllAsync()
    {
        var rows = await _db.AppSettings.ToListAsync();
        var dict = new Dictionary<string, string>(Defaults);
        foreach (var r in rows) dict[r.Key] = r.Value ?? "";
        return dict;
    }

    public async Task<string> GetAsync(string key)
    {
        var row = await _db.AppSettings.FindAsync(key);
        return row?.Value ?? Defaults.GetValueOrDefault(key, "");
    }

    public async Task<int> GetIntAsync(string key, int fallback = 0)
        => int.TryParse(await GetAsync(key), out var v) ? v : fallback;

    public async Task<double> GetDoubleAsync(string key, double fallback = 0)
        => double.TryParse(await GetAsync(key), out var v) ? v : fallback;

    public async Task SetAsync(string key, string value)
    {
        var row = await _db.AppSettings.FindAsync(key);
        if (row == null) _db.AppSettings.Add(new AppSetting { Key = key, Value = value });
        else row.Value = value;
        await _db.SaveChangesAsync();
    }

    public async Task SetAsync(Dictionary<string, string> values)
    {
        foreach (var (k, v) in values) await SetAsync(k, v);
    }
}
