using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Infrastructure.Sync;

namespace RwaExplorer.Tests.Sync;

/// <summary>Clock the tests can move forward.</summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    public ManualTimeProvider(DateTimeOffset start)
    {
        Now = start;
    }

    public DateTimeOffset Now { get; set; }

    public override DateTimeOffset GetUtcNow()
    {
        return Now;
    }

    public void Advance(TimeSpan delta)
    {
        Now += delta;
    }
}

/// <summary>In-memory SQLite database shared by several DbContext instances (same provider as production).</summary>
internal sealed class TestDatabase : IAsyncDisposable
{
    private TestDatabase(SqliteConnection connection)
    {
        Connection = connection;
    }

    public SqliteConnection Connection { get; }

    public static async Task<TestDatabase> CreateAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var database = new TestDatabase(connection);
        await using AppDbContext db = database.NewContext();
        await DatabaseInitializer.InitializeAsync(db);
        return database;
    }

    public DbContextOptions<AppDbContext> Options
    {
        get { return new DbContextOptionsBuilder<AppDbContext>().UseSqlite(Connection).Options; }
    }

    public AppDbContext NewContext()
    {
        return new AppDbContext(Options);
    }

    public ValueTask DisposeAsync()
    {
        return Connection.DisposeAsync();
    }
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

    public Dictionary<string, RwaDetailDto> Details { get; } = new Dictionary<string, RwaDetailDto>
    {
        ["nvidia"] = Fixtures.Deserialize<RwaDetailDto>("rwas-nvidia-tokens.json"),
        ["gold"] = Fixtures.Deserialize<RwaDetailDto>("rwas-gold-tokens.json"),
    };

    public HashSet<string> FailingRwaIds { get; } = new HashSet<string>();

    public bool FailOnchain { get; set; }

    /// <summary>Mints the onchain endpoint "does not know" (simulates a token missing from tokens/multi).</summary>
    public HashSet<string> MissingOnchain { get; } = new HashSet<string>();

    public Dictionary<string, int> Calls { get; } = new Dictionary<string, int>();

    /// <summary>Price/market cap history served per coin (null → unknown coin).</summary>
    public Func<string, int, MarketChartDto?> Charts { get; set; } = (coinId, days) => null;

    public HashSet<string> FailingCharts { get; } = new HashSet<string>();

    public List<(string CoinId, int Days)> ChartCalls { get; } = new List<(string CoinId, int Days)>();

    public Task<bool> PingAsync(CancellationToken ct = default)
    {
        return Task.FromResult(true);
    }

    public Task<IReadOnlyList<RwaIssuerDto>> GetRwaIssuersAsync(CancellationToken ct = default)
    {
        IReadOnlyList<RwaIssuerDto> issuers = Fixtures.Deserialize<List<RwaIssuerDto>>("rwas-issuers-list.json");
        return Count("issuers", issuers);
    }

    /// <summary>Extra Solana tokens served by an issuer on top of those derived from <see cref="Details"/>.</summary>
    public Dictionary<string, List<RwaIssuerTokenDto>> ExtraIssuerTokens { get; } = new Dictionary<string, List<RwaIssuerTokenDto>>();

    public HashSet<string> FailingIssuers { get; } = new HashSet<string>();

    /// <summary>What /rwas/list serves: RWAs without market data are only there.</summary>
    public List<RwaListItemDto> ListItems { get; } = new List<RwaListItemDto>();

    /// <summary>Like the real endpoint: the issuer's tokens (here, those of the fixture RWAs), without their RWA.</summary>
    public Task<RwaIssuerDetailDto?> GetRwaIssuerAsync(string issuerId, CancellationToken ct = default)
    {
        Count("issuer", 0);
        if (FailingIssuers.Contains(issuerId))
        {
            throw new CoinGeckoException($"issuer down {issuerId}");
        }

        var tokens = new List<RwaIssuerTokenDto>();
        foreach (RwaDetailDto detail in Details.Values)
        {
            foreach (RwaTokenDto token in detail.Tokens ?? new List<RwaTokenDto>())
            {
                if (token.IssuerDetails != null && token.IssuerDetails.Id == issuerId)
                {
                    tokens.Add(new RwaIssuerTokenDto(token.Id, token.Symbol, token.Name, token.Platforms));
                }
            }
        }

        tokens.AddRange(ExtraIssuerTokens.GetValueOrDefault(issuerId) ?? new List<RwaIssuerTokenDto>());
        return Task.FromResult<RwaIssuerDetailDto?>(new RwaIssuerDetailDto(issuerId, issuerId, null, tokens));
    }

    public Task<IReadOnlyList<RwaListItemDto>> GetRwaListAsync(CancellationToken ct = default)
    {
        IReadOnlyList<RwaListItemDto> list = ListItems;
        return Count("list", list);
    }

    public Task<IReadOnlyList<RwaMarketDto>> GetRwaMarketsAsync(int page, int perPage = 250, CancellationToken ct = default)
    {
        IReadOnlyList<RwaMarketDto> markets = new List<RwaMarketDto>();
        if (page == 1)
        {
            markets = Markets;
        }

        return Count("markets", markets);
    }

    public Task<IReadOnlyList<RwaMarketDto>> GetRwaMarketsByIdsAsync(IReadOnlyCollection<string> rwaIds, CancellationToken ct = default)
    {
        IReadOnlyList<RwaMarketDto> markets = Markets.Where(m => rwaIds.Contains(m.Id)).ToList();
        return Count("marketsByIds", markets);
    }

    public Task<RwaDetailDto?> GetRwaAsync(string rwaId, CancellationToken ct = default)
    {
        Count("detail", 0);
        if (FailingRwaIds.Contains(rwaId))
        {
            throw new CoinGeckoException($"boom {rwaId}");
        }

        return Task.FromResult(Details.GetValueOrDefault(rwaId));
    }

    /// <summary>Tickers served per (RWA id, page); null → unknown RWA.</summary>
    public Func<string, int, CancellationToken, Task<RwaTickersDto?>> Tickers { get; set; } =
        (rwaId, page, ct) => Task.FromResult<RwaTickersDto?>(null);

    public Task<RwaTickersDto?> GetRwaTickersAsync(string rwaId, bool depth = true, int page = 1, CancellationToken ct = default)
    {
        Count("tickers", 0);
        return Tickers(rwaId, page, ct);
    }

    public Task<IReadOnlyList<CoinMarketDto>> GetCoinMarketsAsync(IReadOnlyCollection<string> coinIds, CancellationToken ct = default)
    {
        IReadOnlyList<CoinMarketDto> coins = _coins.Where(c => coinIds.Contains(c.Id)).ToList();
        return Count("coins", coins);
    }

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
        for (DateTime at = nowUtc.AddDays(-days); at <= nowUtc; at = at.AddHours(1))
        {
            if (skip != null && skip(at))
            {
                continue;
            }

            long ms = new DateTimeOffset(at, TimeSpan.Zero).ToUnixTimeMilliseconds();
            prices.Add(new double[] { ms, price });
            caps.Add(new double[] { ms, marketCap });
        }

        return new MarketChartDto(prices, caps, null);
    }

    public Task<IReadOnlyList<OnchainTokenDto>> GetSolanaTokensAsync(IReadOnlyCollection<string> mints, CancellationToken ct = default)
    {
        if (FailOnchain)
        {
            throw new CoinGeckoException("onchain down");
        }

        IReadOnlyList<OnchainTokenDto> tokens = _onchain
            .Where(o => mints.Contains(o.Address) && !MissingOnchain.Contains(o.Address))
            .ToList();
        return Count("onchain", tokens);
    }

    public Task<IReadOnlyList<OnchainPoolDto>> GetSolanaTokenPoolsAsync(string mint, CancellationToken ct = default)
    {
        IReadOnlyList<OnchainPoolDto> pools = new List<OnchainPoolDto>();
        return Task.FromResult(pools);
    }

    public Task<WalletBalancesDto?> GetSolanaWalletBalancesAsync(string walletAddress, int page = 1, CancellationToken ct = default)
    {
        return Task.FromResult<WalletBalancesDto?>(null);
    }

    private Task<T> Count<T>(string endpoint, T value)
    {
        Calls[endpoint] = Calls.GetValueOrDefault(endpoint) + 1;
        return Task.FromResult(value);
    }
}

/// <summary>Sync job whose behaviour each test scripts.</summary>
internal sealed class FakeJob : ISyncJob
{
    public FakeJob(string name = "fake", TimeSpan? interval = null)
    {
        Name = name;
        Interval = interval ?? TimeSpan.FromMinutes(15);
    }

    public string Name { get; }

    public TimeSpan Interval { get; }

    public Func<SyncJobResult> Behaviour { get; set; } = () => new SyncJobResult(1, "ok");

    public int Runs { get; private set; }

    public Task<SyncJobResult> RunAsync(CancellationToken ct)
    {
        Runs++;
        return Task.FromResult(Behaviour());
    }
}
