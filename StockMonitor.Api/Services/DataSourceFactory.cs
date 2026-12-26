using Microsoft.Extensions.DependencyInjection;
using StockMonitor.Api.Adapters;

namespace StockMonitor.Api.Services;

/// <summary>按设置返回当前数据源适配器</summary>
public class DataSourceFactory
{
    private readonly IServiceProvider _sp;
    private readonly SettingsService _settings;

    public DataSourceFactory(IServiceProvider sp, SettingsService settings)
    {
        _sp = sp;
        _settings = settings;
    }

    public async Task<IDataSourceAdapter> GetAsync()
    {
        var name = await _settings.GetAsync("adapter");
        if (name == "tushare")
        {
            var token = await _settings.GetAsync("tushare_token");
            var tushare = new TushareAdapter(token);
            return tushare; // 桩实现：调用时各方法返回 null/空，同步服务会报错提示
        }
        return (IDataSourceAdapter)_sp.GetRequiredService<IDataSourceAdapter>();
    }
}
