using RwaExplorer.Core.Domain;

namespace RwaExplorer.Core.Analytics.Insights;

/// <summary>
/// "High value, can't sell": tokens whose verified Solana value is at least <see cref="InsightOptions.IlliquidMinValueUsd"/>
/// but whose liquidity class is Illiquid. Notable when there are at least <see cref="InsightOptions.IlliquidMinCount"/>.
/// Only verified values (Ok or Capped) count. Does not need the week-ago state.
/// </summary>
public sealed class HighValueIlliquidRule : IInsightRule
{
    private readonly InsightOptions _options;

    public HighValueIlliquidRule(InsightOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    public string Id
    {
        get { return InsightRuleIds.HighValueIlliquid; }
    }

    public Insight? Evaluate(MarketState now, MarketState? weekAgo)
    {
        ArgumentNullException.ThrowIfNull(now);

        List<TokenStateRow> matches = now.Tokens
            .Where(t => t.LiquidityClass == LiquidityClass.Illiquid)
            .Where(t => t.TrustedValueUsd != null && t.TrustedValueUsd.Value >= _options.IlliquidMinValueUsd)
            .OrderByDescending(t => t.TrustedValueUsd!.Value)
            .ThenBy(t => t.TokenId)
            .ToList();
        if (matches.Count == 0 || matches.Count < _options.IlliquidMinCount)
        {
            return null;
        }

        TokenStateRow top = matches[0];
        double combined = matches.Sum(t => t.TrustedValueUsd!.Value);
        string threshold = InsightFormat.Money(_options.IlliquidMinValueUsd);
        string leader = top.Label + " (" + InsightFormat.Money(top.TrustedValueUsd!.Value) + " of value, " + LiquidityText(top) + ")";

        string headline;
        if (matches.Count == 1)
        {
            headline = "1 token worth over " + threshold + " is illiquid on Solana DEXs: " + leader + ".";
        }
        else
        {
            headline = InsightFormat.Count(matches.Count, "token", "tokens") + " worth over " + threshold
                + " each are illiquid on Solana DEXs (" + InsightFormat.Money(combined) + " combined), led by " + leader + ".";
        }

        var data = new InsightData();
        data.Add("count", matches.Count);
        data.Add("min_value_usd", _options.IlliquidMinValueUsd);
        data.Add("combined_value_usd", combined);
        data.Add("top_value_usd", top.TrustedValueUsd);
        data.Add("top_liquidity_usd", top.UsableLiquidityUsd);
        data.Label("top_token", top.Label);
        data.Label("top_mint", top.Mint);
        return data.ToInsight(Id, headline);
    }

    private static string LiquidityText(TokenStateRow token)
    {
        double? liquidity = token.UsableLiquidityUsd;
        if (liquidity == null)
        {
            return "no known DEX liquidity";
        }

        return InsightFormat.Money(liquidity.Value) + " of liquidity";
    }
}
