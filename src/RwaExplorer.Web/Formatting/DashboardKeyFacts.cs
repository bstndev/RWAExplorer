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
        AddIfNotNull(facts, UnverifiedTokens(summary));

        if (facts.Count > MaxFacts)
        {
            return facts.Take(MaxFacts).ToList();
        }

        return facts;
    }

    /// <summary>"Stocks hold 62.1% of the verified value."</summary>
    public static MatrixInsight? LargestAssetType(MarketSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        double total = summary.Totals.ValueUsd;
        if (total <= 0)
        {
            return null;
        }

        foreach (MarketAggregate type in summary.ByAssetType)
        {
            if (type.Key == MarketAggregator.UnknownKey)
            {
                continue;
            }

            if (type.ValueUsd <= 0)
            {
                return null;
            }

            string text = DisplayFormat.AssetType(type.Key) + " hold " + DisplayFormat.Ratio(type.ValueUsd / total) + " of the verified value.";
            return new MatrixInsight(text, Links.Tokens("type", type.Key));
        }

        return null;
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

    /// <summary>"8 tokens have no verified value and are left out of the totals."</summary>
    public static MatrixInsight? UnverifiedTokens(MarketSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        int count = summary.Totals.TokensWithoutTrustedValue;
        if (count == 0)
        {
            return null;
        }

        string text = count == 1
            ? "1 token has no verified value and is left out of the totals."
            : DisplayFormat.Count(count) + " tokens have no verified value and are left out of the totals.";
        return new MatrixInsight(text, "/about#value");
    }

    private static void AddIfNotNull(List<MatrixInsight> facts, MatrixInsight? fact)
    {
        if (fact != null)
        {
            facts.Add(fact);
        }
    }
}
