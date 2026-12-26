using Microsoft.EntityFrameworkCore;
using StockMonitor.Api.Data;
using StockMonitor.Api.Entities;

namespace StockMonitor.Api.Services;

// ———————————————————— DTO ————————————————————

public record AlertItem(
    string Type,            // valuation_low / valuation_high / report_due / ex_dividend / sync_stale
    string Level,           // info / warn / danger
    string Code, string Name,
    string Message,
    DateTime? DueDate);

public record MonitorDto
{
    public List<AlertItem> Alerts { get; set; } = new();
    public List<ReportCalendarItem> ReportCalendar { get; set; } = new();
    public DateTime GeneratedAt { get; set; } = DateTime.Now;
}

public record ReportCalendarItem(string Code, string Name, string Period, DateTime DueDate, string Status);

// ———————————————————— 服务 ————————————————————

/// <summary>
/// 监控中心：估值跨线提醒（买卖纪律-04）、财报日历（纪律-24：4/30、8/31、10/31）、
/// 分红除权提醒、数据同步状态。
/// </summary>
public class MonitorService
{
    private readonly AppDbContext _db;
    private readonly ValuationService _valuation;
    private readonly SettingsService _settings;

    public MonitorService(AppDbContext db, ValuationService valuation, SettingsService settings)
    {
        _db = db; _valuation = valuation; _settings = settings;
    }

    public async Task<MonitorDto> GetAsync(CancellationToken ct = default)
    {
        var stocks = await _db.Stocks.AsNoTracking().ToListAsync(ct);
        var alerts = new List<AlertItem>();

        foreach (var s in stocks)
        {
            try
            {
                var state = await _valuation.GetStateAsync(s.Code, null, ct);
                if (state.PeState == "低估" || state.PeState == "严重低估")
                    alerts.Add(new AlertItem("valuation_low", "info", s.Code, s.Name,
                        $"PE {state.CurrentPe:F1} 进入低估区（低于均值-1σ {state.PeBand?.Lower1:F1}），是买入区间", state.LastTradeDate));
                else if (state.PeState == "高估" || state.PeState == "偏高")
                    alerts.Add(new AlertItem("valuation_high", "warn", s.Code, s.Name,
                        $"PE {state.CurrentPe:F1} 处于高估区（高于均值+1σ {state.PeBand?.Upper1:F1}），可考虑分批减仓", state.LastTradeDate));

                if (state.PePercentile <= 10)
                    alerts.Add(new AlertItem("valuation_low", "info", s.Code, s.Name,
                        $"PE 分位 {state.PePercentile:F0}%，接近窗口期最低水平", null));
                if (state.CurrentPs > await _settings.GetDoubleAsync("rule.ps_max", 10))
                    alerts.Add(new AlertItem("valuation_high", "danger", s.Code, s.Name,
                        $"市销率 {state.CurrentPs:F1} 超过红线，存在泡沫特征", null));
            }
            catch { /* 单只股票异常不影响整体 */ }

            // 除权提醒：未来 30 天内除权日
            var upcomingDiv = await _db.Dividends.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Code == s.Code && x.ExDividendDate != null
                    && x.ExDividendDate >= DateTime.Today && x.ExDividendDate <= DateTime.Today.AddDays(30), ct);
            if (upcomingDiv != null)
                alerts.Add(new AlertItem("ex_dividend", "info", s.Code, s.Name,
                    $"将于 {upcomingDiv.ExDividendDate:MM-dd} 除权除息：{upcomingDiv.ImplPlan}", upcomingDiv.ExDividendDate));
        }

        // 财报日历：年报/一季报 4-30、半年报 8-31、三季报 10-31，从今天向后找最近的截止日
        var calendar = new List<ReportCalendarItem>();
        var nextDates = NextReportDates();
        foreach (var s in stocks)
        {
            var latest = await _db.Performances.AsNoTracking()
                .Where(x => x.Code == s.Code).OrderByDescending(x => x.ReportDate).FirstOrDefaultAsync(ct);
            if (latest?.NoticeDate == null) continue;
            var due = nextDates.FirstOrDefault(d => d >= DateTime.Today && d > latest.NoticeDate.Value.Date);
            if (due == default) continue;   // 无下一个财报截止日（FirstOrDefault 返回 0001-01-01）
            var status = (due - DateTime.Today).TotalDays <= 14 ? "临近发布" : "待发布";
            calendar.Add(new ReportCalendarItem(s.Code, s.Name, DescribePeriod(due), due, status));
        }
        calendar.Sort((a, b) => a.DueDate.CompareTo(b.DueDate));

        // 同步过期提醒（超过 7 天未同步）
        foreach (var s in stocks.Where(x => x.LastSyncAt == null || (DateTime.Now - x.LastSyncAt.Value).TotalDays > 7))
            alerts.Add(new AlertItem("sync_stale", "warn", s.Code, s.Name,
                s.LastSyncAt == null ? "从未同步过数据" : $"数据已 {(DateTime.Now - s.LastSyncAt.Value).TotalDays:F0} 天未更新", null));

        return new MonitorDto { Alerts = alerts, ReportCalendar = calendar.Take(30).ToList() };
    }

    private static List<DateTime> NextReportDates()
    {
        var dates = new List<DateTime>();
        for (int y = DateTime.Today.Year - 1; y <= DateTime.Today.Year + 1; y++)
        {
            dates.Add(new DateTime(y, 4, 30));
            dates.Add(new DateTime(y, 8, 31));
            dates.Add(new DateTime(y, 10, 31));
        }
        return dates;
    }

    private static string DescribePeriod(DateTime due) => due.Month switch
    {
        4 => "年报 + 一季报（4-30 截止）",
        8 => "半年报（8-31 截止）",
        10 => "三季报（10-31 截止）",
        _ => due.ToString("yyyy-MM-dd"),
    };
}
