using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Infrastructure.Sync;

namespace RwaExplorer.Tests.Sync;

/// <summary>Clock the tests can move forward.</summary>
internal sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan delta) => Now += delta;
}

/// <summary>In-memory SQLite database shared by several DbContext instances (same provider as production).</summary>
internal sealed class TestDatabase : IAsyncDisposable
{
    private TestDatabase(SqliteConnection connection) => Connection = connection;

    public SqliteConnection Connection { get; }

    public static async Task<TestDatabase> CreateAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var database = new TestDatabase(connection);
        await using var db = database.NewContext();
        await DatabaseInitializer.InitializeAsync(db);
        return database;
    }

    public DbContextOptions<AppDbContext> Options => new DbContextOptionsBuilder<AppDbContext>().UseSqlite(Connection).Options;

    public AppDbContext NewContext() => new(Options);

    public ValueTask DisposeAsync() => Connection.DisposeAsync();
}

/// <summary>Fake CoinGecko client serving the real POC payloads (fixtures). Counts calls per endpoint.</summary>
internal sealed class FakeCoinGeckoClient : ICoinGeckoClient
{
    private readonly List<OnchainTokenDto> _onchain =
        Fixtures.Deserialize<OnchainEnvelope<OnchainTokenDto>>("onchain-solana-tokens-multi.json").Data!
            .Select(d => d.Attributes!).ToList();

    private readonly List<CoinMarketDto> _coins = Fixtures.Deserialize<List<CoinMarketDto>>("coins-markets.json");

    public CoinGeckoPlan Plan { get; init; } = CoinGeckoPlan.Pro;

    public List<RwaMarketDto> Markets { get; } = Fixtures.Deserialize<List<RwaMarketDto>>("rwas-markets.json");

    public Dictionary<string, RwaDetailDto> Details { get; } = new()
    {
        ["nvidia"] = Fixtures.Deserialize<RwaDetailDto>("rwas-nvidia-tokens.json"),
        ["gold"] = Fixtures.Deserialize<RwaDetailDto>("rwas-gold-tokens.json"),
    };

    public HashSet<string> FailingRwaIds { get; } = [];

    public bool FailOnchain { get; set; }

    /// <summary>Mints the onchain endpoint "does not know" (simulates a token missing from tokens/multi).</summary>
    public HashSet<string> MissingOnchain { get; } = [];

    public Dictionary<string, int> Calls { get; } = [];

    public Task<bool> PingAsync(CancellationToken ct = default) => Task.FromResult(true);

    public Task<IReadOnlyList<RwaIssuerDto>> GetRwaIssuersAsync(CancellationToken ct = default) =>
        Count("issuers", (IReadOnlyList<RwaIssuerDto>)Fixtures.Deserialize<List<RwaIssuerDto>>("rwas-issuers-list.json"));

    public Task<IReadOnlyList<RwaListItemDto>> GetRwaListAsync(CancellationToken ct = default) =>
        Count("list", (IReadOnlyList<RwaListItemDto>)[]);

    public Task<IReadOnlyList<RwaMarketDto>> GetRwaMarketsAsync(int page, int perPage = 250, CancellationToken ct = default) =>
        Count("markets", (IReadOnlyList<RwaMarketDto>)(page == 1 ? Markets : []));

    public Task<IReadOnlyList<RwaMarketDto>> GetRwaMarketsByIdsAsync(IReadOnlyCollection<string> rwaIds, CancellationToken ct = default) =>
        Count("marketsByIds", (IReadOnlyList<RwaMarketDto>)Markets.Where(m => rwaIds.Contains(m.Id)).ToList());

    public Task<RwaDetailDto?> GetRwaAsync(string rwaId, CancellationToken ct = default)
    {
        Count("detail", 0);
        if (FailingRwaIds.Contains(rwaId))
        {
            throw new CoinGeckoException($"boom {rwaId}");
        }

        return Task.FromResult(Details.GetValueOrDefault(rwaId));
    }

    public Task<RwaTickersDto?> GetRwaTickersAsync(string rwaId, bool depth = true, CancellationToken ct = default) =>
        Task.FromResult<RwaTickersDto?>(null);

    public Task<IReadOnlyList<CoinMarketDto>> GetCoinMarketsAsync(IReadOnlyCollection<string> coinIds, CancellationToken ct = default) =>
        Count("coins", (IReadOnlyList<CoinMarketDto>)_coins.Where(c => coinIds.Contains(c.Id)).ToList());

    /// <summary>Price/market cap history served per coin (null → unknown coin).</summary>
    public Func<string, int, MarketChartDto?> Charts { get; set; } = (_, _) => null;

    public HashSet<string> FailingCharts { get; } = [];

    public List<(string CoinId, int Days)> ChartCalls { get; } = [];

    public Task<MarketChartDto?> GetCoinMarketChartAsync(string coinId, int days, CancellationToken ct = default)
    {
        ChartCalls.Add((coinId, days));
        if (FailingCharts.Contains(coinId))
        {
            throw new CoinGeckoException($"chart down {coinId}");
        }

        return Task.FromResult(Charts(coinId, days));
    }

    /// <summary>Hourly chart over <paramref name="days"/> days up to <paramref name="nowUtc"/>, constant price and market cap.</summary>
    public static MarketChartDto HourlyChart(DateTime nowUtc, int days, double price, double marketCap, Func<DateTime, bool>? skip = null)
    {
        var prices = new List<double[]>();
        var caps = new List<double[]>();
        for (var at = nowUtc.AddDays(-days); at <= nowUtc; at = at.AddHours(1))
        {
            if (skip?.Invoke(at) == true)
            {
                continue;
            }

            var ms = new DateTimeOffset(at, TimeSpan.Zero).ToUnixTimeMilliseconds();
            prices.Add([ms, price]);
            caps.Add([ms, marketCap]);
        }

        return new MarketChartDto(prices, caps, null);
    }

    public Task<IReadOnlyList<OnchainTokenDto>> GetSolanaTokensAsync(IReadOnlyCollection<string> mints, CancellationToken ct = default)
    {
        if (FailOnchain)
        {
            throw new CoinGeckoException("onchain down");
        }

        return Count("onchain", (IReadOnlyList<OnchainTokenDto>)_onchain
            .Where(o => mints.Contains(o.Address) && !MissingOnchain.Contains(o.Address)).ToList());
    }

    public Task<IReadOnlyList<OnchainPoolDto>> GetSolanaTokenPoolsAsync(string mint, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<OnchainPoolDto>>([]);

    public Task<WalletBalancesDto?> GetSolanaWalletBalancesAsync(string walletAddress, int page = 1, CancellationToken ct = default) =>
        Task.FromResult<WalletBalancesDto?>(null);

    private Task<T> Count<T>(string endpoint, T value)
    {
        Calls[endpoint] = Calls.GetValueOrDefault(endpoint) + 1;
        return Task.FromResult(value);
    }
}

/// <summary>Sync job whose behaviour each test scripts.</summary>
internal sealed class FakeJob(string name = "fake", TimeSpan? interval = null) : ISyncJob
{
    public string Name { get; } = name;

    public TimeSpan Interval { get; } = interval ?? TimeSpan.FromMinutes(15);

    public Func<SyncJobResult> Behaviour { get; set; } = () => new SyncJobResult(1, "ok");

    public int Runs { get; private set; }

    public Task<SyncJobResult> RunAsync(CancellationToken ct)
    {
        Runs++;
        return Task.FromResult(Behaviour());
    }
}
