using RwaExplorer.Core.Domain;

namespace RwaExplorer.Core.Analytics;

/// <summary>Thresholds of the dashboard lists. Defaults match the liquidity classes and the Pulse insight rules.</summary>
public sealed record DashboardOptions
{
    public static DashboardOptions Default { get; } = new DashboardOptions();

    /// <summary>Most rows of each list (gainers, losers, high value / low liquidity). Default 5.</summary>
    public int ListSize { get; init; } = 5;

    /// <summary>
    /// Top movers: only tokens with at least this DEX liquidity on Solana compete, so a nearly empty pool cannot
    /// top the list. Default $50,000 (the liquidity floor of the Tradable class).
    /// </summary>
    public double MoverMinLiquidityUsd { get; init; } = LiquidityThresholds.Default.TradableMinLiquidityUsd;

    /// <summary>
    /// Top movers: a 24-hour change larger than this, in percent, up or down, is treated as a data error and left out.
    /// Tokenized stocks, funds and commodities do not move that much in a day. Default 50 %.
    /// </summary>
    public double MoverMaxAbsChangePct { get; init; } = 50;

    /// <summary>High value / low liquidity: smallest verified Solana value of a token to list it. Default $1M.</summary>
    public double HighValueMinUsd { get; init; } = 1_000_000;
}

/// <summary>Largest 24-hour price rises and falls.</summary>
/// <param name="Gainers">Largest rises first.</param>
/// <param name="Losers">Largest falls first.</param>
/// <param name="CandidateCount">Tokens that passed the filters (usable change, enough liquidity, no anomaly).</param>
public sealed record TopMovers(
    IReadOnlyList<TokenStateRow> Gainers,
    IReadOnlyList<TokenStateRow> Losers,
    int CandidateCount);

/// <summary>Tokens worth a lot on Solana that cannot be traded in size.</summary>
/// <param name="Top">Largest verified value first, at most <see cref="DashboardOptions.ListSize"/>.</param>
/// <param name="MatchCount">Every token that matches the rule (not only the listed ones).</param>
/// <param name="CombinedValueUsd">Verified value of all matching tokens.</param>
public sealed record HighValueLowLiquidityList(
    IReadOnlyList<TokenStateRow> Top,
    int MatchCount,
    double CombinedValueUsd);

/// <summary>Lists shown by the dashboard, computed from the latest token states. Pure and deterministic.</summary>
public static class DashboardFacts
{
    /// <summary>
    /// Top 24-hour gainers and losers. A token competes when its 24-hour change is a finite number no larger than
    /// <see cref="DashboardOptions.MoverMaxAbsChangePct"/> in size, its DEX liquidity is at least
    /// <see cref="DashboardOptions.MoverMinLiquidityUsd"/>, and its onchain price is not flagged as an anomaly.
    /// A missing change is never read as 0: the token is left out. A change of exactly 0 is neither a gain nor a loss.
    /// Ties are broken by token id.
    /// </summary>
    public static TopMovers Movers(IEnumerable<TokenStateRow> tokens, DashboardOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        DashboardOptions o = options ?? DashboardOptions.Default;

        List<TokenStateRow> candidates = new List<TokenStateRow>();
        foreach (TokenStateRow token in tokens)
        {
            if (IsMoverCandidate(token, o))
            {
                candidates.Add(token);
            }
        }

        List<TokenStateRow> gainers = candidates
            .Where(t => t.PriceChange24hPct!.Value > 0)
            .OrderByDescending(t => t.PriceChange24hPct!.Value)
            .ThenBy(t => t.TokenId)
            .Take(o.ListSize)
            .ToList();
        List<TokenStateRow> losers = candidates
            .Where(t => t.PriceChange24hPct!.Value < 0)
            .OrderBy(t => t.PriceChange24hPct!.Value)
            .ThenBy(t => t.TokenId)
            .Take(o.ListSize)
            .ToList();

        return new TopMovers(gainers, losers, candidates.Count);
    }

    /// <summary>
    /// High value / low liquidity: tokens whose verified Solana value (status Ok or Capped) is at least
    /// <see cref="DashboardOptions.HighValueMinUsd"/> and whose liquidity class is Thin or Illiquid, i.e. they have a
    /// DEX pool, but it holds less than the Tradable floor, or less than the Tradable share of the value, or barely
    /// trades. Tokens without any known pool (class No data) are left out: their liquidity is unknown, not low.
    /// Sorted by verified value, largest first, then by token id.
    /// </summary>
    public static HighValueLowLiquidityList HighValueLowLiquidity(IEnumerable<TokenStateRow> tokens, DashboardOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        DashboardOptions o = options ?? DashboardOptions.Default;

        List<TokenStateRow> matches = tokens
            .Where(t => t.LiquidityClass == LiquidityClass.Thin || t.LiquidityClass == LiquidityClass.Illiquid)
            .Where(t => t.TrustedValueUsd != null && t.TrustedValueUsd.Value >= o.HighValueMinUsd)
            .OrderByDescending(t => t.TrustedValueUsd!.Value)
            .ThenBy(t => t.TokenId)
            .ToList();

        double combined = matches.Sum(t => t.TrustedValueUsd!.Value);
        return new HighValueLowLiquidityList(matches.Take(o.ListSize).ToList(), matches.Count, combined);
    }

    private static bool IsMoverCandidate(TokenStateRow token, DashboardOptions options)
    {
        double? change = Numbers.Finite(token.PriceChange24hPct);
        if (change == null || Math.Abs(change.Value) > options.MoverMaxAbsChangePct)
        {
            return false;
        }

        if (token.PriceAnomaly)
        {
            return false;
        }

        double? liquidity = token.UsableLiquidityUsd;
        return liquidity != null && liquidity.Value >= options.MoverMinLiquidityUsd;
    }
}
