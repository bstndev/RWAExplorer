namespace RwaExplorer.Core.Analytics.Insights;

/// <summary>
/// Largest price gap between two Solana versions (tokens) of the same RWA, in percent of the lower price.
/// Compares onchain DEX prices, the prices a Solana trader actually gets; the reference price is not used because
/// versions valued from the same aggregated RWA price would always show a 0 % gap.
/// Both tokens need at least <see cref="InsightOptions.PriceGapMinLiquidityUsd"/> of DEX liquidity, since a thin pool
/// can show any price. Notable when the gap is at least <see cref="InsightOptions.PriceGapMinPct"/>; gaps above
/// <see cref="InsightOptions.PriceGapMaxPct"/> are ignored as implausible. Does not need the week-ago state.
/// </summary>
public sealed class VersionPriceGapRule : IInsightRule
{
    private readonly InsightOptions _options;

    public VersionPriceGapRule(InsightOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    public string Id
    {
        get { return InsightRuleIds.VersionPriceGap; }
    }

    public Insight? Evaluate(MarketState now, MarketState? weekAgo)
    {
        ArgumentNullException.ThrowIfNull(now);

        var gaps = new List<PriceGap>();
        IEnumerable<IGrouping<string, TokenStateRow>> byRwa = now.Tokens
            .Where(t => t.UsableLiquidityUsd != null && t.UsableLiquidityUsd.Value >= _options.PriceGapMinLiquidityUsd)
            .Where(t => Numbers.Positive(t.OnchainPriceUsd) != null)
            .GroupBy(t => t.RwaId, StringComparer.Ordinal);
        foreach (IGrouping<string, TokenStateRow> rwa in byRwa)
        {
            List<TokenStateRow> tokens = rwa.ToList();
            if (tokens.Count < 2)
            {
                continue;
            }

            TokenStateRow low = tokens.OrderBy(t => t.OnchainPriceUsd!.Value).ThenBy(t => t.TokenId).First();
            TokenStateRow high = tokens.OrderByDescending(t => t.OnchainPriceUsd!.Value).ThenBy(t => t.TokenId).First();
            if (low.TokenId == high.TokenId)
            {
                continue;
            }

            double gapPct = (high.OnchainPriceUsd!.Value - low.OnchainPriceUsd!.Value) / low.OnchainPriceUsd.Value * 100;
            if (gapPct >= _options.PriceGapMinPct && gapPct <= _options.PriceGapMaxPct)
            {
                gaps.Add(new PriceGap(rwa.Key, low, high, gapPct));
            }
        }

        if (gaps.Count == 0)
        {
            return null;
        }

        PriceGap largest = gaps
            .OrderByDescending(g => g.GapPct)
            .ThenBy(g => g.RwaId, StringComparer.Ordinal)
            .First();
        double lowPrice = largest.Low.OnchainPriceUsd!.Value;
        double highPrice = largest.High.OnchainPriceUsd!.Value;

        string headline = "Largest price gap between two versions of " + largest.Low.RwaName + " on Solana: "
            + largest.Low.Label + " at " + InsightFormat.Price(lowPrice) + " vs "
            + largest.High.Label + " at " + InsightFormat.Price(highPrice)
            + " (" + InsightFormat.Percent(largest.GapPct) + ").";

        var data = new InsightData();
        data.Add("gap_pct", largest.GapPct);
        data.Add("low_price_usd", lowPrice);
        data.Add("high_price_usd", highPrice);
        data.Add("low_liquidity_usd", largest.Low.UsableLiquidityUsd);
        data.Add("high_liquidity_usd", largest.High.UsableLiquidityUsd);
        data.Add("min_liquidity_usd", _options.PriceGapMinLiquidityUsd);
        data.Label("rwa_id", largest.RwaId);
        data.Label("rwa_name", largest.Low.RwaName);
        data.Label("low_token", largest.Low.Label);
        data.Label("low_mint", largest.Low.Mint);
        data.Label("high_token", largest.High.Label);
        data.Label("high_mint", largest.High.Mint);
        return data.ToInsight(Id, headline);
    }

    private readonly record struct PriceGap(string RwaId, TokenStateRow Low, TokenStateRow High, double GapPct);
}
