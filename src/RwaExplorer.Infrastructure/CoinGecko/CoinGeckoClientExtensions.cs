namespace RwaExplorer.Infrastructure.CoinGecko;

public static class CoinGeckoClientExtensions
{
    /// <summary>Upper bound on pages read for one RWA: a safety net, the largest RWAs fit in two pages.</summary>
    public const int DefaultMaxTickerPages = 3;

    /// <summary>Fixed page size of /rwas/{id}/tickers.</summary>
    public const int TickersPerPage = 100;

    /// <summary>
    /// All tickers of an RWA with market depth. The endpoint returns 100 tickers per page: pages are read until an
    /// empty (or short) page, at most <paramref name="maxPages"/>. Tickers are sorted by volume, so reading only the
    /// first page misses the smaller DEX pools. Returns null when the RWA is unknown (404 on page 1).
    /// </summary>
    public static async Task<IReadOnlyList<TickerDto>?> GetAllRwaTickersAsync(
        this ICoinGeckoClient client, string rwaId, int maxPages = DefaultMaxTickerPages, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPages, 1);

        var tickers = new List<TickerDto>();
        for (int page = 1; page <= maxPages; page++)
        {
            RwaTickersDto? response = await client.GetRwaTickersAsync(rwaId, depth: true, page, ct).ConfigureAwait(false);
            if (response == null)
            {
                if (page == 1)
                {
                    return null;
                }

                break;
            }

            if (response.Tickers == null || response.Tickers.Count == 0)
            {
                break;
            }

            tickers.AddRange(response.Tickers);
            if (response.Tickers.Count < TickersPerPage)
            {
                // A partial page is the last one: no need to spend a call on the empty page after it.
                break;
            }
        }

        return tickers;
    }
}
