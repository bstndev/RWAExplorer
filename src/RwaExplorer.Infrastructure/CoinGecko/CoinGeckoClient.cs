using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;

namespace RwaExplorer.Infrastructure.CoinGecko;

/// <summary>Typed access to the CoinGecko endpoints used by RWAExplorer.</summary>
public interface ICoinGeckoClient
{
    CoinGeckoPlan Plan { get; }

    Task<bool> PingAsync(CancellationToken ct = default);

    Task<IReadOnlyList<RwaIssuerDto>> GetRwaIssuersAsync(CancellationToken ct = default);
    Task<IReadOnlyList<RwaListItemDto>> GetRwaListAsync(CancellationToken ct = default);
    Task<IReadOnlyList<RwaMarketDto>> GetRwaMarketsAsync(int page, int perPage = 250, CancellationToken ct = default);

    /// <summary>Aggregated tokenized market data for specific RWA ids (max 250).</summary>
    Task<IReadOnlyList<RwaMarketDto>> GetRwaMarketsByIdsAsync(IReadOnlyCollection<string> rwaIds, CancellationToken ct = default);
    Task<RwaDetailDto?> GetRwaAsync(string rwaId, CancellationToken ct = default);

    /// <summary>Analyst+ only.</summary>
    Task<RwaTickersDto?> GetRwaTickersAsync(string rwaId, bool depth = true, CancellationToken ct = default);

    Task<IReadOnlyList<CoinMarketDto>> GetCoinMarketsAsync(IReadOnlyCollection<string> coinIds, CancellationToken ct = default);
    Task<MarketChartDto?> GetCoinMarketChartAsync(string coinId, int days, CancellationToken ct = default);

    Task<IReadOnlyList<OnchainTokenDto>> GetSolanaTokensAsync(IReadOnlyCollection<string> mints, CancellationToken ct = default);
    Task<IReadOnlyList<OnchainPoolDto>> GetSolanaTokenPoolsAsync(string mint, CancellationToken ct = default);

    /// <summary>Analyst+ only.</summary>
    Task<WalletBalancesDto?> GetSolanaWalletBalancesAsync(string walletAddress, int page = 1, CancellationToken ct = default);
}

public sealed class CoinGeckoClient : ICoinGeckoClient
{
    /// <summary>CoinGecko error code for "endpoint not available on your plan".</summary>
    private const string PlanRestrictedErrorCode = "10005";

    private readonly HttpClient _http;
    private readonly CoinGeckoOptions _options;

    public CoinGeckoClient(HttpClient http, IOptions<CoinGeckoOptions> options)
    {
        _http = http;
        _options = options.Value;

        _http.BaseAddress ??= _options.EffectiveBaseUrl;
        // The resilience handler enforces per-attempt and total timeouts; this is only an outer safety net.
        _http.Timeout = TimeSpan.FromSeconds((_options.TimeoutSeconds * 4) + 10);
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("RWAExplorer/0.1");
        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            _http.DefaultRequestHeaders.Add(_options.ApiKeyHeader, _options.ApiKey);
        }
    }

    public CoinGeckoPlan Plan => _options.Plan;

    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(new Uri("ping", UriKind.Relative), ct).ConfigureAwait(false);
        return response.IsSuccessStatusCode;
    }

    public async Task<IReadOnlyList<RwaIssuerDto>> GetRwaIssuersAsync(CancellationToken ct = default) =>
        await GetAsync<List<RwaIssuerDto>>("rwas/issuers/list", ct).ConfigureAwait(false) ?? [];

    public async Task<IReadOnlyList<RwaListItemDto>> GetRwaListAsync(CancellationToken ct = default) =>
        await GetAsync<List<RwaListItemDto>>("rwas/list", ct).ConfigureAwait(false) ?? [];

    public async Task<IReadOnlyList<RwaMarketDto>> GetRwaMarketsAsync(int page, int perPage = 250, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(perPage, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(perPage, 250);
        return await GetAsync<List<RwaMarketDto>>(
            Invariant($"rwas/markets?per_page={perPage}&page={page}"), ct).ConfigureAwait(false) ?? [];
    }

    public async Task<IReadOnlyList<RwaMarketDto>> GetRwaMarketsByIdsAsync(IReadOnlyCollection<string> rwaIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(rwaIds);
        if (rwaIds.Count == 0)
        {
            return [];
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(rwaIds.Count, 250, nameof(rwaIds));
        return await GetAsync<List<RwaMarketDto>>(
            $"rwas/markets?per_page=250&ids={string.Join(',', rwaIds.Select(Escape))}", ct).ConfigureAwait(false) ?? [];
    }

    public Task<RwaDetailDto?> GetRwaAsync(string rwaId, CancellationToken ct = default) =>
        GetAsync<RwaDetailDto>($"rwas/{Escape(rwaId)}?tokens=true", ct);

    public Task<RwaTickersDto?> GetRwaTickersAsync(string rwaId, bool depth = true, CancellationToken ct = default)
    {
        RequirePro("rwas/{id}/tickers");
        return GetAsync<RwaTickersDto>(
            $"rwas/{Escape(rwaId)}/tickers?depth={(depth ? "true" : "false")}&dex_pair_format=contract_address", ct);
    }

    public async Task<IReadOnlyList<CoinMarketDto>> GetCoinMarketsAsync(IReadOnlyCollection<string> coinIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(coinIds);
        if (coinIds.Count == 0)
        {
            return [];
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(coinIds.Count, 250, nameof(coinIds));
        var ids = string.Join(',', coinIds.Select(Escape));
        return await GetAsync<List<CoinMarketDto>>(
            $"coins/markets?vs_currency=usd&per_page=250&ids={ids}", ct).ConfigureAwait(false) ?? [];
    }

    public Task<MarketChartDto?> GetCoinMarketChartAsync(string coinId, int days, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(days, 1);
        return GetAsync<MarketChartDto>(Invariant($"coins/{Escape(coinId)}/market_chart?vs_currency=usd&days={days}"), ct);
    }

    public async Task<IReadOnlyList<OnchainTokenDto>> GetSolanaTokensAsync(IReadOnlyCollection<string> mints, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mints);
        if (mints.Count == 0)
        {
            return [];
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(mints.Count, _options.OnchainBatchSize, nameof(mints));
        var envelope = await GetAsync<OnchainEnvelope<OnchainTokenDto>>(
            $"onchain/networks/solana/tokens/multi/{string.Join(',', mints.Select(Escape))}", ct).ConfigureAwait(false);
        return Attributes(envelope);
    }

    public async Task<IReadOnlyList<OnchainPoolDto>> GetSolanaTokenPoolsAsync(string mint, CancellationToken ct = default)
    {
        var envelope = await GetAsync<OnchainEnvelope<OnchainPoolDto>>(
            $"onchain/networks/solana/tokens/{Escape(mint)}/pools", ct).ConfigureAwait(false);
        return Attributes(envelope);
    }

    public async Task<WalletBalancesDto?> GetSolanaWalletBalancesAsync(string walletAddress, int page = 1, CancellationToken ct = default)
    {
        RequirePro("onchain/wallets/{address}/balances");
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        var envelope = await GetAsync<WalletBalancesEnvelope>(
            Invariant($"onchain/wallets/{Escape(walletAddress)}/balances?networks=solana&per_page=100&page={page}"), ct).ConfigureAwait(false);
        return envelope?.Data?.Attributes;
    }

    // ───────────── plumbing ─────────────

    private async Task<T?> GetAsync<T>(string relativeUrl, CancellationToken ct)
    {
        using var response = await _http.GetAsync(new Uri(relativeUrl, UriKind.Relative), ct).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
        {
            return await response.Content.ReadFromJsonAsync<T>(CoinGeckoJson.Options, ct).ConfigureAwait(false);
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return default;
        }

        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var endpoint = relativeUrl.Split('?')[0];
        if (body.Contains(PlanRestrictedErrorCode, StringComparison.Ordinal))
        {
            throw new PlanRestrictedException(endpoint, _options.Plan, response.StatusCode);
        }

        // Never include request headers (API key) in the message.
        throw new CoinGeckoException(
            $"CoinGecko {(int)response.StatusCode} on '{endpoint}': {Truncate(body, 300)}", response.StatusCode);
    }

    private void RequirePro(string endpoint)
    {
        if (_options.Plan != CoinGeckoPlan.Pro)
        {
            throw new PlanRestrictedException(endpoint, _options.Plan);
        }
    }

    private static List<T> Attributes<T>(OnchainEnvelope<T>? envelope) =>
        envelope?.Data?.Select(d => d.Attributes).OfType<T>().ToList() ?? [];

    private static string Escape(string value) => Uri.EscapeDataString(value);

    private static string Invariant(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max] + "…";
}
