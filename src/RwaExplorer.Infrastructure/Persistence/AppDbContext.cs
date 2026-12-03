using Microsoft.EntityFrameworkCore;
using RwaExplorer.Core.Domain;

namespace RwaExplorer.Infrastructure.Persistence;

/// <summary>
/// SQLite cache of CoinGecko data and our own snapshots. Fully rebuildable from the API,
/// so the schema is created with EnsureCreated (no migrations during the hackathon).
/// Portable types only: double for metrics, DateTime in UTC, enums stored as strings.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Issuer> Issuers => Set<Issuer>();
    public DbSet<Rwa> Rwas => Set<Rwa>();
    public DbSet<Token> Tokens => Set<Token>();
    public DbSet<TokenSnapshot> TokenSnapshots => Set<TokenSnapshot>();
    public DbSet<TokenDepth> TokenDepths => Set<TokenDepth>();
    public DbSet<DailyMetric> DailyMetrics => Set<DailyMetric>();
    public DbSet<PulseReport> PulseReports => Set<PulseReport>();
    public DbSet<SyncState> SyncStates => Set<SyncState>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Issuer>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(128);
            e.Property(x => x.Name).HasMaxLength(256);
        });

        modelBuilder.Entity<Rwa>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(128);
            e.Property(x => x.Name).HasMaxLength(256);
            e.Property(x => x.Symbol).HasMaxLength(64);
            e.Property(x => x.AssetType).HasMaxLength(32);
            e.HasIndex(x => x.AssetType);
        });

        modelBuilder.Entity<Token>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Chain).HasMaxLength(64);
            e.Property(x => x.Address).HasMaxLength(128);
            e.HasIndex(x => new { x.Chain, x.Address }).IsUnique();
            e.HasIndex(x => x.RwaId);
            e.HasIndex(x => x.IssuerId);
            e.HasIndex(x => x.CoinGeckoCoinId);
            e.HasOne(x => x.Rwa).WithMany(r => r.Tokens).HasForeignKey(x => x.RwaId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Issuer).WithMany().HasForeignKey(x => x.IssuerId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<TokenSnapshot>(e =>
        {
            e.HasKey(x => new { x.TokenId, x.AtUtc });
            e.HasIndex(x => x.AtUtc);
            e.Property(x => x.ReferencePriceSource).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.ValueStatus).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.LiquidityClass).HasConversion<string>().HasMaxLength(16);
            e.HasOne(x => x.Token).WithMany().HasForeignKey(x => x.TokenId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TokenDepth>(e =>
        {
            e.HasKey(x => new { x.TokenId, x.AtUtc });
            e.HasOne(x => x.Token).WithMany().HasForeignKey(x => x.TokenId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DailyMetric>(e =>
        {
            e.HasKey(x => new { x.Date, x.Key });
            e.Property(x => x.Key).HasMaxLength(64);
        });

        modelBuilder.Entity<PulseReport>(e => e.HasKey(x => x.Date));

        modelBuilder.Entity<SyncState>(e =>
        {
            e.HasKey(x => x.JobName);
            e.Property(x => x.JobName).HasMaxLength(64);
            e.Property(x => x.LastMessage).HasMaxLength(2000);
        });
    }
}
