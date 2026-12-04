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

    /// <summary>All tokens of one issuer (all chains, no pagination), without their RWA.</summary>
    Task<RwaIssuerDetailDto?> GetRwaIssuerAsync(string issuerId, CancellationToken ct = default);
    Task<IReadOnlyList<RwaListItemDto>> GetRwaListAsync(CancellationToken ct = default);
    Task<IReadOnlyList<RwaMarketDto>> GetRwaMarketsAsync(int page, int perPage = 250, CancellationToken ct = default);

    /// <summary>Aggregated tokenized market data for specific RWA ids (max 250).</summary>
    Task<IReadOnlyList<RwaMarketDto>> GetRwaMarketsByIdsAsync(IReadOnlyCollection<string> rwaIds, CancellationToken ct = default);
    Task<RwaDetailDto?> GetRwaAsync(string rwaId, CancellationToken ct = default);

    /// <summary>
    /// Analyst+ only. One page of 100 tickers (CEX and DEX, all chains); DEX tickers carry contract addresses
    /// (upper-cased) as base and target. See <see cref="CoinGeckoClientExtensions.GetAllRwaTickersAsync"/> for all pages.
    /// </summary>
    Task<RwaTickersDto?> GetRwaTickersAsync(string rwaId, bool depth = true, int page = 1, CancellationToken ct = default);

    Task<IReadOnlyList<CoinMarketDto>> GetCoinMarketsAsync(IReadOnlyCollection<string> coinIds, CancellationToken ct = default);
    Task<MarketChartDto?> GetCoinMarketChartAsync(string coinId, int days, CancellationToken ct = default);

    Task<IReadOnlyList<OnchainTokenDto>> GetSolanaTokensAsync(IReadOnlyCollection<string> mints, CancellationToken ct = default);
    Task<IReadOnlyList<OnchainPoolDto>> GetSolanaTokenPoolsAsync(string mint, CancellationToken ct = default);

    /// <summary>Analyst+ only. One page of <see cref="CoinGeckoClient.WalletBalancesPerPage"/> balances.</summary>
    Task<WalletBalancesDto?> GetSolanaWalletBalancesAsync(string walletAddress, int page = 1, CancellationToken ct = default);
}

public sealed class CoinGeckoClient : ICoinGeckoClient
{
    /// <summary>CoinGecko error code for "endpoint not available on your plan".</summary>
    private const string PlanRestrictedErrorCode = "10005";

    /// <summary>Page size requested from the wallet balances endpoint: a shorter page is the last one.</summary>
    public const int WalletBalancesPerPage = 100;

    private readonly HttpClient _http;
    private readonly CoinGeckoOptions _options;

    public CoinGeckoClient(HttpClient http, IOptions<CoinGeckoOptions> options)
    {
        _http = http;
        _options = options.Value;

        if (_http.BaseAddress == null)
        {
            _http.BaseAddress = _options.EffectiveBaseUrl;
        }

        // The resilience handler enforces per-attempt and total timeouts; this is only an outer safety net.
        _http.Timeout = TimeSpan.FromSeconds((_options.TimeoutSeconds * 4) + 10);
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("RWAExplorer/0.1");
        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            _http.DefaultRequestHeaders.Add(_options.ApiKeyHeader, _options.ApiKey);
        }
    }

    public CoinGeckoPlan Plan
    {
        get { return _options.Plan; }
    }

    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        using HttpResponseMessage response = await _http.GetAsync(new Uri("ping", UriKind.Relative), ct).ConfigureAwait(false);
        return response.IsSuccessStatusCode;
    }

    public async Task<IReadOnlyList<RwaIssuerDto>> GetRwaIssuersAsync(CancellationToken ct = default)
    {
        List<RwaIssuerDto>? issuers = await GetAsync<List<RwaIssuerDto>>("rwas/issuers/list", ct).ConfigureAwait(false);
        return issuers ?? new List<RwaIssuerDto>();
    }

    public Task<RwaIssuerDetailDto?> GetRwaIssuerAsync(string issuerId, CancellationToken ct = default)
    {
        return GetAsync<RwaIssuerDetailDto>($"rwas/issuers/{Escape(issuerId)}", ct);
    }

    public async Task<IReadOnlyList<RwaListItemDto>> GetRwaListAsync(CancellationToken ct = default)
    {
        List<RwaListItemDto>? rwas = await GetAsync<List<RwaListItemDto>>("rwas/list", ct).ConfigureAwait(false);
        return rwas ?? new List<RwaListItemDto>();
    }

    public async Task<IReadOnlyList<RwaMarketDto>> GetRwaMarketsAsync(int page, int perPage = 250, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(perPage, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(perPage, 250);
        List<RwaMarketDto>? markets = await GetAsync<List<RwaMarketDto>>(
            Invariant($"rwas/markets?per_page={perPage}&page={page}"), ct).ConfigureAwait(false);
        return markets ?? new List<RwaMarketDto>();
    }

    public async Task<IReadOnlyList<RwaMarketDto>> GetRwaMarketsByIdsAsync(IReadOnlyCollection<string> rwaIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(rwaIds);
        if (rwaIds.Count == 0)
        {
            return new List<RwaMarketDto>();
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(rwaIds.Count, 250, nameof(rwaIds));
        string ids = string.Join(',', rwaIds.Select(Escape));
        List<RwaMarketDto>? markets = await GetAsync<List<RwaMarketDto>>(
            $"rwas/markets?per_page=250&ids={ids}", ct).ConfigureAwait(false);
        return markets ?? new List<RwaMarketDto>();
    }

    public Task<RwaDetailDto?> GetRwaAsync(string rwaId, CancellationToken ct = default)
    {
        return GetAsync<RwaDetailDto>($"rwas/{Escape(rwaId)}?tokens=true", ct);
    }

    public Task<RwaTickersDto?> GetRwaTickersAsync(string rwaId, bool depth = true, int page = 1, CancellationToken ct = default)
    {
        RequirePro("rwas/{id}/tickers");
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        string depthValue = depth ? "true" : "false";
        return GetAsync<RwaTickersDto>(
            Invariant($"rwas/{Escape(rwaId)}/tickers?depth={depthValue}&dex_pair_format=contract_address&page={page}"), ct);
    }

    public async Task<IReadOnlyList<CoinMarketDto>> GetCoinMarketsAsync(IReadOnlyCollection<string> coinIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(coinIds);
        if (coinIds.Count == 0)
        {
            return new List<CoinMarketDto>();
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(coinIds.Count, 250, nameof(coinIds));
        string ids = string.Join(',', coinIds.Select(Escape));
        List<CoinMarketDto>? markets = await GetAsync<List<CoinMarketDto>>(
            $"coins/markets?vs_currency=usd&per_page=250&ids={ids}", ct).ConfigureAwait(false);
        return markets ?? new List<CoinMarketDto>();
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
            return new List<OnchainTokenDto>();
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(mints.Count, _options.OnchainBatchSize, nameof(mints));
        string addresses = string.Join(',', mints.Select(Escape));
        OnchainEnvelope<OnchainTokenDto>? envelope = await GetAsync<OnchainEnvelope<OnchainTokenDto>>(
            $"onchain/networks/solana/tokens/multi/{addresses}", ct).ConfigureAwait(false);
        return Attributes(envelope);
    }

    public async Task<IReadOnlyList<OnchainPoolDto>> GetSolanaTokenPoolsAsync(string mint, CancellationToken ct = default)
    {
        OnchainEnvelope<OnchainPoolDto>? envelope = await GetAsync<OnchainEnvelope<OnchainPoolDto>>(
            $"onchain/networks/solana/tokens/{Escape(mint)}/pools", ct).ConfigureAwait(false);
        return Attributes(envelope);
    }

    public async Task<WalletBalancesDto?> GetSolanaWalletBalancesAsync(string walletAddress, int page = 1, CancellationToken ct = default)
    {
        RequirePro("onchain/wallets/{address}/balances");
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        WalletBalancesEnvelope? envelope = await GetAsync<WalletBalancesEnvelope>(
            Invariant($"onchain/wallets/{Escape(walletAddress)}/balances?networks=solana&per_page={WalletBalancesPerPage}&page={page}"), ct).ConfigureAwait(false);
        return envelope?.Data?.Attributes;
    }

    // ───────────── plumbing ─────────────

    private async Task<T?> GetAsync<T>(string relativeUrl, CancellationToken ct)
    {
        using HttpResponseMessage response = await _http.GetAsync(new Uri(relativeUrl, UriKind.Relative), ct).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
        {
            return await response.Content.ReadFromJsonAsync<T>(CoinGeckoJson.Options, ct).ConfigureAwait(false);
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return default;
        }

        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        string endpoint = relativeUrl.Split('?')[0];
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

    private static List<T> Attributes<T>(OnchainEnvelope<T>? envelope)
    {
        if (envelope == null || envelope.Data == null)
        {
            return new List<T>();
        }

        return envelope.Data.Select(d => d.Attributes).OfType<T>().ToList();
    }

    private static string Escape(string value)
    {
        return Uri.EscapeDataString(value);
    }

    private static string Invariant(FormattableString value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }

    private static string Truncate(string value, int max)
    {
        if (value.Length <= max)
        {
            return value;
        }

        return string.Concat(value.AsSpan(0, max), "…");
    }
}
