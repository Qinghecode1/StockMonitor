using Microsoft.EntityFrameworkCore;
using StockMonitor.Api.Data;
using StockMonitor.Api.Entities;

namespace StockMonitor.Api.Services;

/// <summary>四部分检查清单（公司筛选-01：填不完就不买）+ 每股买入理由备注</summary>
public class ChecklistService
{
    /// <summary>清单字段定义（来自《股票投资前的检查清单Checklist》一期）</summary>
    public static readonly (int Part, string Key, string Label, string Placeholder)[] Fields =
    {
        // —— 第一部分：企业基本情况 ——
        (1, "full_name", "公司全称", "股票简称之外的工商全称"),
        (1, "mission", "使命与愿景", "官网/财报里抄；从使命表述看公司战略"),
        (1, "core_product", "核心产品", "卖什么？客户是谁？"),
        (1, "pricing_power", "产品是否具有定价权", "是 / 否 / 不知道（后续研究）"),
        (1, "market_space", "市场空间", "增量还是存量？市占率趋势？海外占比？"),
        (1, "ownership", "股权架构", "国企/民企/家族/分散，控制权是否稳定"),
        // —— 第二部分：所属行业 ——
        (2, "industry", "所属行业", ""),
        (2, "industry_cycle", "行业周期", "导入期 / 成长期 / 成熟期 / 衰退期"),
        (2, "competition", "竞争格局", "百舸争流 / 一超多强 / 巨头垄断"),
        (2, "value_chain", "微笑曲线位置", "研发设计 / 制造组装 / 品牌营销服务"),
        (2, "bargaining", "上下游议价能力", "对供应商与客户谁强谁弱"),
        // —— 第三部分：财务指标 ——
        (3, "revenue_trend", "业绩趋势图结论", "10年营收是否持续增长（软件业绩页可复核）"),
        (3, "balance_conclusion", "资产负债表结论", "现金 vs 短债 vs 应收（软件财务页可复核）"),
        (3, "roe_conclusion", "ROE 结论", "近3~5年 ROE 是否 ≥15%（软件利润页可复核）"),
        (3, "dividend_safety", "分红安全性", "分红持续性/现金覆盖/派现募资比"),
        // —— 第四部分：股价信息 ——
        (4, "market_cap_compare", "市值横向对比", "同行可比公司市值与业务质量"),
        (4, "pe_ps_trend", "PE/PS 趋势", "当前处于历史什么位置（软件估值页可复核）"),
        (4, "chip_position", "筹码获利比例", "低位买入降低被套概率"),
        (4, "self_question", "空仓自问：如果现在空仓，我还会买它吗？", "会 / 不会 / 待定"),
    };

    private readonly AppDbContext _db;
    public ChecklistService(AppDbContext db) { _db = db; }

    public async Task<object> GetAsync(string code, CancellationToken ct = default)
    {
        var saved = await _db.ChecklistItems.AsNoTracking().Where(x => x.Code == code).ToListAsync(ct);
        var map = saved.ToDictionary(x => $"{x.Part}:{x.FieldKey}", x => x.FieldValue);
        var items = Fields.Select(f => new
        {
            part = f.Part,
            key = f.Key,
            label = f.Label,
            placeholder = f.Placeholder,
            value = map.GetValueOrDefault($"{f.Part}:{f.Key}"),
        }).ToList();
        var filled = items.Count(x => !string.IsNullOrWhiteSpace(x.value));
        return new
        {
            items,
            filled,
            total = Fields.Length,
            completeness = Math.Round(filled * 100.0 / Fields.Length, 0),
            parts = new[] {
                new { part = 1, title = "① 企业基本情况" },
                new { part = 2, title = "② 所属行业" },
                new { part = 3, title = "③ 财务指标" },
                new { part = 4, title = "④ 股价信息" },
            },
        };
    }

    public async Task SaveAsync(string code, Dictionary<string, string?> values, CancellationToken ct = default)
    {
        foreach (var (key, value) in values)
        {
            var sep = key.IndexOf(':');
            if (sep <= 0) continue;
            var part = int.Parse(key[..sep]);
            var fieldKey = key[(sep + 1)..];
            if (!Fields.Any(f => f.Part == part && f.Key == fieldKey)) continue;
            var item = await _db.ChecklistItems.FirstOrDefaultAsync(x => x.Code == code && x.Part == part && x.FieldKey == fieldKey, ct);
            if (item == null)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    _db.ChecklistItems.Add(new ChecklistItem
                    {
                        Code = code, Part = part, FieldKey = fieldKey, FieldValue = value, UpdatedAt = DateTime.Now
                    });
            }
            else if (string.IsNullOrWhiteSpace(value)) _db.ChecklistItems.Remove(item);
            else { item.FieldValue = value; item.UpdatedAt = DateTime.Now; }
        }
        await _db.SaveChangesAsync(ct);
    }
}
