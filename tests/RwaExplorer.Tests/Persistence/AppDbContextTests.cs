using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.Persistence;

namespace RwaExplorer.Tests.Persistence;

/// <summary>Schema checks on a real (in-memory) SQLite database, same provider as production.</summary>
public sealed class AppDbContextTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new SqliteConnection("Data Source=:memory:");
    private AppDbContext _db = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);
        await DatabaseInitializer.InitializeAsync(_db);
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task Snapshots_can_be_sorted_by_value_and_enums_are_stored_as_text()
    {
        DateTime now = DateTime.UtcNow;
        _db.Issuers.Add(new Issuer { Id = "xstocks-ecosystem", Name = "xStocks", UpdatedAtUtc = now });
        _db.Rwas.Add(new Rwa { Id = "nvidia", Name = "Nvidia", Symbol = "nvda", AssetType = "stock", UpdatedAtUtc = now });
        var a = new Token { RwaId = "nvidia", IssuerId = "xstocks-ecosystem", Chain = Chains.Solana, Address = "MintA", FirstSeenAtUtc = now, LastSeenAtUtc = now };
        var b = new Token { RwaId = "nvidia", IssuerId = "xstocks-ecosystem", Chain = Chains.Solana, Address = "MintB", FirstSeenAtUtc = now, LastSeenAtUtc = now };
        _db.Tokens.AddRange(a, b);
        await _db.SaveChangesAsync();

        _db.TokenSnapshots.AddRange(
            new TokenSnapshot { TokenId = a.Id, AtUtc = now, SolanaValueUsd = 1_000, LiquidityClass = LiquidityClass.Thin, ValueStatus = ValueStatus.Ok },
            new TokenSnapshot { TokenId = b.Id, AtUtc = now, SolanaValueUsd = 5_000, LiquidityClass = LiquidityClass.Tradable, ValueStatus = ValueStatus.Capped });
        await _db.SaveChangesAsync();

        // ORDER BY on a double column runs in SQLite (decimal would not translate).
        List<int> ordered = await _db.TokenSnapshots.OrderByDescending(s => s.SolanaValueUsd).Select(s => s.TokenId).ToListAsync();
        Assert.Equal(new[] { b.Id, a.Id }, ordered);

        // Enum filters translate to SQL on the string column.
        Assert.Equal(1, await _db.TokenSnapshots.CountAsync(s => s.LiquidityClass == LiquidityClass.Tradable));

        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT LiquidityClass FROM TokenSnapshots ORDER BY SolanaValueUsd DESC LIMIT 1";
        Assert.Equal("Tradable", await cmd.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Chain_and_address_are_unique()
    {
        DateTime now = DateTime.UtcNow;
        _db.Rwas.Add(new Rwa { Id = "gold", Name = "Gold", Symbol = "xau", UpdatedAtUtc = now });
        _db.Tokens.Add(new Token { RwaId = "gold", Chain = Chains.Solana, Address = "SameMint", FirstSeenAtUtc = now, LastSeenAtUtc = now });
        await _db.SaveChangesAsync();

        _db.Tokens.Add(new Token { RwaId = "gold", Chain = Chains.Solana, Address = "SameMint", FirstSeenAtUtc = now, LastSeenAtUtc = now });
        await Assert.ThrowsAsync<DbUpdateException>(() => _db.SaveChangesAsync());
    }

    [Fact]
    public async Task Daily_metrics_use_date_and_key_as_key()
    {
        var day = new DateOnly(2026, 12, 3);
        _db.DailyMetrics.Add(new DailyMetric { Date = day, Key = "solana.value", Value = 873_400_000 });
        _db.DailyMetrics.Add(new DailyMetric { Date = day, Key = "solana.liquidity", Value = 38_200_000 });
        await _db.SaveChangesAsync();

        DailyMetric value = await _db.DailyMetrics.SingleAsync(m => m.Date == day && m.Key == "solana.value");
        Assert.Equal(873_400_000, value.Value);
    }
}
