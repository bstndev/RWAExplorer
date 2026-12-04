namespace RwaExplorer.Core.Analytics.Insights;

/// <summary>The Solana RWA market at one point in time: every token's state and the totals derived from them.</summary>
public sealed class MarketState
{
    /// <param name="atUtc">Time the state describes (normally the time of its most recent snapshot).</param>
    /// <param name="tokens">One row per Solana token.</param>
    public MarketState(DateTime atUtc, IEnumerable<TokenStateRow> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        AtUtc = atUtc;
        Tokens = tokens.OrderBy(t => t.TokenId).ToList();
        Summary = MarketAggregator.Summarize(Tokens.Select(t => t.ToMarketRow()));
    }

    public DateTime AtUtc { get; }

    /// <summary>Token rows, sorted by token id.</summary>
    public IReadOnlyList<TokenStateRow> Tokens { get; }

    /// <summary>Totals of <see cref="Tokens"/> (computed here, so they always match the rows).</summary>
    public MarketSummary Summary { get; }
}
