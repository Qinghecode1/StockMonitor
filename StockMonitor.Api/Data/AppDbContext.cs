using Microsoft.EntityFrameworkCore;
using StockMonitor.Api.Entities;

namespace StockMonitor.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Stock> Stocks => Set<Stock>();
    public DbSet<PerformanceRecord> Performances => Set<PerformanceRecord>();
    public DbSet<BalanceSheet> BalanceSheets => Set<BalanceSheet>();
    public DbSet<CashFlowRecord> CashFlows => Set<CashFlowRecord>();
    public DbSet<DividendRecord> Dividends => Set<DividendRecord>();
    public DbSet<BonusFinancingYear> BonusFinancingYears => Set<BonusFinancingYear>();
    public DbSet<BonusFinancingSummary> BonusFinancingSummaries => Set<BonusFinancingSummary>();
    public DbSet<ValuationRecord> Valuations => Set<ValuationRecord>();
    public DbSet<MarketIndexRecord> MarketIndexRecords => Set<MarketIndexRecord>();
    public DbSet<ChecklistItem> ChecklistItems => Set<ChecklistItem>();
    public DbSet<Holding> Holdings => Set<Holding>();
    public DbSet<SyncState> SyncStates => Set<SyncState>();
    public DbSet<AppSetting> AppSettings => Set<AppSetting>();

    protected override void OnModelCreating(ModelBuilder mb)
    {
        mb.Entity<Stock>().HasKey(x => x.Code);
        mb.Entity<BonusFinancingSummary>().HasKey(x => x.Code);
        mb.Entity<AppSetting>().HasKey(x => x.Key);

        mb.Entity<PerformanceRecord>().HasIndex(x => new { x.Code, x.ReportDate }).IsUnique();
        mb.Entity<BalanceSheet>().HasIndex(x => new { x.Code, x.ReportDate }).IsUnique();
        mb.Entity<CashFlowRecord>().HasIndex(x => new { x.Code, x.ReportDate }).IsUnique();
        mb.Entity<ValuationRecord>().HasIndex(x => new { x.Code, x.TradeDate }).IsUnique();
        mb.Entity<BonusFinancingYear>().HasIndex(x => new { x.Code, x.Year }).IsUnique();
        mb.Entity<MarketIndexRecord>().HasIndex(x => new { x.IndexCode, x.TradeDate }).IsUnique();
        mb.Entity<ChecklistItem>().HasIndex(x => new { x.Code, x.Part, x.FieldKey }).IsUnique();
        mb.Entity<SyncState>().HasIndex(x => new { x.Code, x.Kind }).IsUnique();

        // SQLite DateTime 以 TEXT 存储时无法排序/比较的兼容处理（默认即可），这里只控制级联
        mb.Entity<Holding>().HasOne<Stock>().WithMany().HasForeignKey(x => x.Code).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<ChecklistItem>().HasOne<Stock>().WithMany().HasForeignKey(x => x.Code).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<PerformanceRecord>().HasOne<Stock>().WithMany().HasForeignKey(x => x.Code).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<BalanceSheet>().HasOne<Stock>().WithMany().HasForeignKey(x => x.Code).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<CashFlowRecord>().HasOne<Stock>().WithMany().HasForeignKey(x => x.Code).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<DividendRecord>().HasOne<Stock>().WithMany().HasForeignKey(x => x.Code).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<BonusFinancingYear>().HasOne<Stock>().WithMany().HasForeignKey(x => x.Code).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<BonusFinancingSummary>().HasOne<Stock>().WithMany().HasForeignKey(x => x.Code).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<ValuationRecord>().HasOne<Stock>().WithMany().HasForeignKey(x => x.Code).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<SyncState>().HasOne<Stock>().WithMany().HasForeignKey(x => x.Code).OnDelete(DeleteBehavior.Cascade);
    }
}
