using Microsoft.EntityFrameworkCore;
using StockMonitor.Api.Adapters;
using StockMonitor.Api.Data;
using StockMonitor.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
        o.JsonSerializerOptions.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
    });

builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddHttpClient<EastmoneyAdapter>();
builder.Services.AddSingleton<IDataSourceAdapter>(sp => sp.GetRequiredService<EastmoneyAdapter>());
builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<DataSourceFactory>();
builder.Services.AddScoped<DataSyncService>();
builder.Services.AddScoped<PoolService>();
builder.Services.AddScoped<AnalysisService>();
builder.Services.AddScoped<ValuationService>();
builder.Services.AddScoped<RuleEngineService>();
builder.Services.AddScoped<ChecklistService>();
builder.Services.AddScoped<PortfolioService>();
builder.Services.AddScoped<MarketService>();
builder.Services.AddScoped<MonitorService>();

// 个人使用：放开 CORS
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

// 建库（SQLite，无需迁移）
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
}

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseCors();
app.MapControllers();
app.MapFallbackToFile("/index.html");

app.Run();
