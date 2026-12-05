using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Web.Models;
using RwaExplorer.Web.Navigation;

namespace RwaExplorer.Web.Formatting;

/// <summary>
/// The "Key facts" list of the dashboard: the matrix facts, then facts about the market's mix computed from the
/// totals. Each one links to the page where the reader can check it.
/// </summary>
public static class DashboardKeyFacts
{
    /// <summary>Most facts listed.</summary>
    public const int MaxFacts = 10;

    public static IReadOnlyList<MatrixInsight> Build(MarketSummary summary, IReadOnlyList<MatrixInsight> matrixFacts)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(matrixFacts);
        var facts = new List<MatrixInsight>(matrixFacts);

        AddIfNotNull(facts, LargestAssetType(summary));
        AddIfNotNull(facts, LiquidityCover(summary));
        AddIfNotNull(facts, TradableTokens(summary));

        if (facts.Count > MaxFacts)
        {
            return facts.Take(MaxFacts).ToList();
        }

        return facts;
    }

    /// <summary>"Stocks hold 79.6% of the DEX liquidity." The asset type with the most DEX liquidity.</summary>
    public static MatrixInsight? LargestAssetType(MarketSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        double total = summary.Totals.LiquidityUsd;
        if (total <= 0)
        {
            return null;
        }

        MarketAggregate? largest = summary.ByAssetType
            .Where(type => type.Key != MarketAggregator.UnknownKey)
            .OrderByDescending(type => type.LiquidityUsd)
            .FirstOrDefault();
        if (largest == null || largest.LiquidityUsd <= 0)
        {
            return null;
        }

        string text = DisplayFormat.AssetType(largest.Key) + " hold " + DisplayFormat.Ratio(largest.LiquidityUsd / total) + " of the DEX liquidity.";
        return new MatrixInsight(text, Links.Tokens("type", largest.Key));
    }

    /// <summary>"DEX liquidity covers 4.2% of the verified value."</summary>
    public static MatrixInsight? LiquidityCover(MarketSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        double? ratio = summary.Totals.LiquidityRatio;
        if (ratio == null)
        {
            return null;
        }

        return new MatrixInsight("DEX liquidity covers " + DisplayFormat.Ratio(ratio) + " of the verified value.", "/tokens");
    }

    /// <summary>"12 of 140 tokens are Tradable."</summary>
    public static MatrixInsight? TradableTokens(MarketSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        MarketAggregate totals = summary.Totals;
        if (totals.TokenCount == 0)
        {
            return null;
        }

        string text = DisplayFormat.Count(totals.TradableCount) + " of " + DisplayFormat.Count(totals.TokenCount)
            + " tokens " + (totals.TradableCount == 1 ? "is" : "are") + " Tradable: deep enough to absorb a trade.";
        return new MatrixInsight(text, Links.Tokens("class", LiquidityText.CssClass(LiquidityClass.Tradable)));
    }

    private static void AddIfNotNull(List<MatrixInsight> facts, MatrixInsight? fact)
    {
        if (fact != null)
        {
            facts.Add(fact);
        }
    }
}
