using Microsoft.EntityFrameworkCore;
using RwaExplorer.Core.Domain;

namespace RwaExplorer.Infrastructure.Persistence;

/// <summary>
/// SQLite cache of CoinGecko data and our own snapshots. The schema is managed by EF Core migrations
/// (see <see cref="DatabaseInitializer"/>).
/// Portable types only: double for metrics, DateTime in UTC, enums stored as strings.
/// </summary>
public sealed class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<Issuer> Issuers { get { return Set<Issuer>(); } }
    public DbSet<Rwa> Rwas { get { return Set<Rwa>(); } }
    public DbSet<Token> Tokens { get { return Set<Token>(); } }
    public DbSet<TokenSnapshot> TokenSnapshots { get { return Set<TokenSnapshot>(); } }
    public DbSet<TokenDepth> TokenDepths { get { return Set<TokenDepth>(); } }
    public DbSet<TokenDepthPool> TokenDepthPools { get { return Set<TokenDepthPool>(); } }
    public DbSet<PulseReport> PulseReports { get { return Set<PulseReport>(); } }
    public DbSet<SyncState> SyncStates { get { return Set<SyncState>(); } }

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

        // Latest state only: one row per token, its pools in a child table (replaced together).
        modelBuilder.Entity<TokenDepth>(e =>
        {
            e.HasKey(x => x.TokenId);
            e.HasOne(x => x.Token).WithOne().HasForeignKey<TokenDepth>(x => x.TokenId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Pools).WithOne(p => p.Depth).HasForeignKey(p => p.TokenId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TokenDepthPool>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.MarketName).HasMaxLength(128);
            e.Property(x => x.MarketId).HasMaxLength(64);
            e.Property(x => x.QuoteAddress).HasMaxLength(128);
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
