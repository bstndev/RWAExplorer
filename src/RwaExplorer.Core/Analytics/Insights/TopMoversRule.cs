namespace RwaExplorer.Core.Analytics.Insights;

/// <summary>
/// Largest 24-hour price rise and fall, among tokens with at least <see cref="InsightOptions.MoverMinLiquidityUsd"/>
/// of DEX liquidity (an illiquid token's price says little). A side is reported when its move is at least
/// <see cref="InsightOptions.MoverMinChangePct"/>; the insight is notable when either side is.
/// Tokens without a 24-hour change or without known liquidity are skipped. Does not need the week-ago state.
/// </summary>
public sealed class TopMoversRule : IInsightRule
{
    private readonly InsightOptions _options;

    public TopMoversRule(InsightOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    public string Id
    {
        get { return InsightRuleIds.TopMovers; }
    }

    public Insight? Evaluate(MarketState now, MarketState? weekAgo)
    {
        ArgumentNullException.ThrowIfNull(now);

        List<TokenStateRow> candidates = now.Tokens
            .Where(t => t.UsableLiquidityUsd != null && t.UsableLiquidityUsd.Value >= _options.MoverMinLiquidityUsd)
            .Where(t => Numbers.Finite(t.PriceChange24hPct) != null)
            .ToList();

        TokenStateRow? up = candidates
            .Where(t => t.PriceChange24hPct!.Value > 0 && t.PriceChange24hPct.Value >= _options.MoverMinChangePct)
            .OrderByDescending(t => t.PriceChange24hPct!.Value)
            .ThenBy(t => t.TokenId)
            .FirstOrDefault();
        TokenStateRow? down = candidates
            .Where(t => t.PriceChange24hPct!.Value < 0 && -t.PriceChange24hPct.Value >= _options.MoverMinChangePct)
            .OrderBy(t => t.PriceChange24hPct!.Value)
            .ThenBy(t => t.TokenId)
            .FirstOrDefault();
        if (up == null && down == null)
        {
            return null;
        }

        string scope = " among tokens with at least " + InsightFormat.Money(_options.MoverMinLiquidityUsd) + " of DEX liquidity: ";
        string headline;
        if (up != null && down != null)
        {
            headline = "Top 24h movers" + scope + Mention(up) + ", " + Mention(down) + ".";
        }
        else if (up != null)
        {
            headline = "Top 24h gainer" + scope + Mention(up) + ".";
        }
        else
        {
            headline = "Top 24h loser" + scope + Mention(down!) + ".";
        }

        var data = new InsightData();
        data.Add("min_liquidity_usd", _options.MoverMinLiquidityUsd);
        if (up != null)
        {
            data.Add("up_change_pct", up.PriceChange24hPct);
            data.Add("up_liquidity_usd", up.UsableLiquidityUsd);
            data.Label("up_token", up.Label);
            data.Label("up_mint", up.Mint);
        }

        if (down != null)
        {
            data.Add("down_change_pct", down.PriceChange24hPct);
            data.Add("down_liquidity_usd", down.UsableLiquidityUsd);
            data.Label("down_token", down.Label);
            data.Label("down_mint", down.Mint);
        }

        return data.ToInsight(Id, headline);
    }

    private static string Mention(TokenStateRow token)
    {
        return token.Label + " " + InsightFormat.SignedPercent(token.PriceChange24hPct!.Value);
    }
}
