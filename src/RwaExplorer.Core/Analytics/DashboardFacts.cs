using RwaExplorer.Core.Domain;

namespace RwaExplorer.Core.Analytics;

/// <summary>Thresholds of the dashboard lists. Defaults match the liquidity classes.</summary>
public sealed record DashboardOptions
{
    public static DashboardOptions Default { get; } = new DashboardOptions();

    /// <summary>Most rows of each list (gainers, losers, most liquid, most traded). Default 6.</summary>
    public int ListSize { get; init; } = 6;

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

}

/// <summary>Largest 24-hour price rises and falls.</summary>
/// <param name="Gainers">Largest rises first.</param>
/// <param name="Losers">Largest falls first.</param>
/// <param name="CandidateCount">Tokens that passed the filters (usable change, enough liquidity, no anomaly).</param>
public sealed record TopMovers(
    IReadOnlyList<TokenStateRow> Gainers,
    IReadOnlyList<TokenStateRow> Losers,
    int CandidateCount);

/// <summary>Tokens ranked by one number on Solana DEXs (liquidity or 24 h volume).</summary>
/// <param name="Top">Highest first, at most <see cref="DashboardOptions.ListSize"/>.</param>
/// <param name="CandidateCount">Tokens with a known, positive value.</param>
public sealed record TokenRanking(
    IReadOnlyList<TokenStateRow> Top,
    int CandidateCount);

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
    /// Most liquid tokens: the largest DEX liquidity on Solana (<see cref="TokenStateRow.UsableLiquidityUsd"/>),
    /// largest first, then by token id. Tokens without a known, positive liquidity are left out.
    /// </summary>
    public static TokenRanking MostLiquid(IEnumerable<TokenStateRow> tokens, DashboardOptions? options = null)
    {
        return Rank(tokens, t => t.UsableLiquidityUsd, options);
    }

    /// <summary>
    /// Most traded tokens: the largest 24-hour volume on Solana DEXs (<see cref="TokenStateRow.Volume24hUsd"/>),
    /// largest first, then by token id. Tokens without a known, positive volume are left out.
    /// </summary>
    public static TokenRanking MostTraded(IEnumerable<TokenStateRow> tokens, DashboardOptions? options = null)
    {
        return Rank(tokens, t => t.Volume24hUsd, options);
    }

    private static TokenRanking Rank(IEnumerable<TokenStateRow> tokens, Func<TokenStateRow, double?> key, DashboardOptions? options)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        DashboardOptions o = options ?? DashboardOptions.Default;

        List<TokenStateRow> candidates = tokens
            .Where(t => key(t) != null && key(t)!.Value > 0)
            .OrderByDescending(t => key(t)!.Value)
            .ThenBy(t => t.TokenId)
            .ToList();

        return new TokenRanking(candidates.Take(o.ListSize).ToList(), candidates.Count);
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
