using System.Globalization;

namespace RwaExplorer.Core.Analytics.Insights;

/// <summary>
/// Number of Solana tokens tracked, and the tokens first seen by the catalog within
/// <see cref="InsightOptions.NewTokensWindow"/>. Notable when at least <see cref="InsightOptions.NewTokensMinCount"/>
/// tokens are new. Needs the week-ago state: it proves the database already tracked the market a week ago,
/// otherwise every token of a freshly filled database would look new.
/// </summary>
public sealed class NewTokensRule : IInsightRule
{
    private readonly InsightOptions _options;

    public NewTokensRule(InsightOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    public string Id
    {
        get { return InsightRuleIds.NewTokens; }
    }

    public Insight? Evaluate(MarketState now, MarketState? weekAgo)
    {
        ArgumentNullException.ThrowIfNull(now);
        if (weekAgo == null || weekAgo.Tokens.Count == 0)
        {
            return null;
        }

        DateTime windowStart = now.AtUtc - _options.NewTokensWindow;
        List<TokenStateRow> fresh = now.Tokens
            .Where(t => t.FirstSeenAtUtc > windowStart && t.FirstSeenAtUtc <= now.AtUtc)
            .OrderBy(t => t.TrustedValueUsd == null ? 1 : 0)
            .ThenByDescending(t => t.TrustedValueUsd ?? 0)
            .ThenBy(t => t.TokenId)
            .ToList();
        if (fresh.Count == 0 || fresh.Count < _options.NewTokensMinCount)
        {
            return null;
        }

        List<string> names = fresh.Select(t => t.Label).ToList();
        int days = (int)Math.Round(_options.NewTokensWindow.TotalDays);
        string headline = InsightFormat.Count(now.Tokens.Count, "token", "tokens") + " tracked on Solana, "
            + fresh.Count.ToString(CultureInfo.InvariantCulture) + " new in the last "
            + InsightFormat.Count(days, "day", "days") + ": "
            + InsightFormat.List(names, _options.MaxListedTokens) + ".";

        var data = new InsightData();
        data.Add("token_count", now.Tokens.Count);
        data.Add("token_count_7d_ago", weekAgo.Tokens.Count);
        data.Add("new_token_count", fresh.Count);
        data.Add("window_days", _options.NewTokensWindow.TotalDays);
        data.Label("new_tokens", string.Join(", ", names));
        data.Label("new_mints", string.Join(", ", fresh.Select(t => t.Mint)));
        return data.ToInsight(Id, headline);
    }
}
