using RwaExplorer.Core.Analytics;
using RwaExplorer.Infrastructure.CoinGecko;

namespace RwaExplorer.Infrastructure.Depth;

/// <summary>CoinGecko ticker → the source-independent input of <see cref="DepthAggregator"/>.</summary>
public static class DepthTickerMapping
{
    public static DepthTicker ToDepthTicker(TickerDto ticker)
    {
        ArgumentNullException.ThrowIfNull(ticker);

        double? volumeUsd = null;
        if (ticker.ConvertedVolume != null && ticker.ConvertedVolume.TryGetValue("usd", out double? usd))
        {
            volumeUsd = usd;
        }

        // CoinGecko always sends both flags; a missing one is read as "not flagged".
        return new DepthTicker(
            ticker.Base,
            ticker.Target,
            ticker.Market?.Name,
            ticker.Market?.Identifier,
            ticker.CostToMoveUpUsd,
            ticker.CostToMoveDownUsd,
            volumeUsd,
            ticker.IsStale == true,
            ticker.IsAnomaly == true);
    }
}
