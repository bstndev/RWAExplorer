using System.Globalization;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Web.Formatting;
using RwaExplorer.Web.Pulse;

namespace RwaExplorer.Web.Models;

/// <summary>
/// Dashboard: key figures, the daily share card ("Pulse"), liquidity by asset type, liquidity reality check,
/// key facts (matrix facts, market mix and the daily read) and top movers.
/// </summary>
/// <param name="Summary">Totals of the latest market state.</param>
/// <param name="Movers">Top 24-hour gainers and losers.</param>
/// <param name="LowLiquidity">Tokens with a high verified value but Thin or Illiquid DEX liquidity.</param>
/// <param name="Options">Thresholds the two lists were built with (quoted in the captions).</param>
/// <param name="Pulse">Daily read of the latest day with data; null until a day has a snapshot close to its midnight.</param>
/// <param name="SharedPulse">Read whose card goes in the preview tags: the one named by a shared link
/// (<c>?d=</c>), otherwise <paramref name="Pulse"/>.</param>
/// <param name="MarketFacts">Key facts of the RWA × issuer matrix (whole market), each linking to the matrix.</param>
public sealed record HomeIndexModel(
    MarketSummary Summary,
    TopMovers Movers,
    HighValueLowLiquidityList LowLiquidity,
    DashboardOptions Options,
    PulseDay? Pulse,
    PulseDay? SharedPulse,
    IReadOnlyList<MatrixInsight> MarketFacts)
{
    public bool HasData
    {
        get { return Summary.Totals.TokenCount > 0; }
    }

    public IReadOnlyList<KpiTileModel> Tiles
    {
        get
        {
            MarketAggregate t = Summary.Totals;

            string valueHint = "Verified value of Solana tokens";
            if (t.TokensWithoutTrustedValue > 0)
            {
                valueHint = DisplayFormat.Count(t.TokensWithoutTrustedValue) + " tokens without a verified value left out";
            }

            return new List<KpiTileModel>
            {
                new KpiTileModel("Tokenized value", DisplayFormat.Usd(t.ValueUsd), valueHint, "/tokens"),
                new KpiTileModel("Onchain liquidity", DisplayFormat.Usd(t.LiquidityUsd),
                    "Liquidity / value: " + DisplayFormat.Ratio(t.LiquidityRatio), "/tokens"),
                new KpiTileModel("RWAs", DisplayFormat.Count(t.RwaCount), null, "/rwas"),
                new KpiTileModel("Issuers", DisplayFormat.Count(t.IssuerCount), null, "/issuers"),
                new KpiTileModel("Tokens", DisplayFormat.Count(t.TokenCount), null, "/tokens"),
            };
        }
    }

    /// <summary>Key facts: matrix facts, the market's mix and the daily read, each with a link (at most ten).</summary>
    public IReadOnlyList<MatrixInsight> KeyFacts
    {
        get { return DashboardKeyFacts.Build(Summary, Pulse, MarketFacts); }
    }

    /// <summary>"12 RWAs exist in 2+ versions on Solana, from different issuers." Computed from the data.</summary>
    public string MultiIssuerSentence
    {
        get
        {
            int count = Summary.MultiIssuerRwaCount;
            if (count == 0)
            {
                return "No RWA exists in 2+ versions on Solana yet.";
            }

            if (count == 1)
            {
                return "1 RWA exists in 2+ versions on Solana, from different issuers.";
            }

            return DisplayFormat.Count(count) + " RWAs exist in 2+ versions on Solana, from different issuers.";
        }
    }

    /// <summary>The rule behind the high value / low liquidity list, with its thresholds.</summary>
    public string LowLiquidityRule
    {
        get
        {
            LiquidityThresholds t = LiquidityThresholds.Default;
            return "Tokens worth at least " + DisplayFormat.UsdRound(Options.HighValueMinUsd)
                + " (verified value) whose liquidity class is Thin or Illiquid: their Solana DEX pools hold less than "
                + DisplayFormat.UsdRound(t.TradableMinLiquidityUsd) + ", or less than " + DisplayFormat.Ratio(t.TradableMinRatio)
                + " of the value, or trade under " + DisplayFormat.UsdRound(t.MinVolume24hUsd)
                + " a day. Tokens with no known pool are left out.";
        }
    }

    /// <summary>"7 tokens match, $210.4M of value combined."</summary>
    public string LowLiquidityTotal
    {
        get
        {
            int count = LowLiquidity.MatchCount;
            string tokens = count == 1 ? "1 token matches" : DisplayFormat.Count(count) + " tokens match";
            return tokens + ", " + DisplayFormat.Usd(LowLiquidity.CombinedValueUsd) + " of value combined.";
        }
    }

    /// <summary>The rule behind the top movers, with its thresholds.</summary>
    public string MoversRule
    {
        get
        {
            string limit = Options.MoverMaxAbsChangePct.ToString("0", CultureInfo.InvariantCulture);
            return "24 h change of the CoinGecko price, among tokens with at least "
                + DisplayFormat.UsdRound(Options.MoverMinLiquidityUsd) + " of DEX liquidity on Solana.\n"
                + "Moves beyond ±" + limit + "% and tokens with an onchain price anomaly are left out.";
        }
    }

    /// <summary>What the daily read compares, and when a fact appears.</summary>
    public string PulseCaption
    {
        get
        {
            if (Pulse == null)
            {
                return "";
            }

            string asOf = "Market at 00:00 UTC on " + PulseLinks.DisplayDate(Pulse.Day);
            if (Pulse.WeekAgo == null)
            {
                return asOf + ". No data from 7 days earlier yet, so weekly changes are left out. "
                    + "A fact is listed only when it crosses its threshold.";
            }

            return asOf + ", compared with 7 days earlier. A fact is listed only when it crosses its threshold.";
        }
    }

    public bool HasMovers
    {
        get { return Movers.Gainers.Count > 0 || Movers.Losers.Count > 0; }
    }

    /// <summary>DEX liquidity / verified value of one token; null when either is unknown.</summary>
    public static double? LiquidityRatio(TokenStateRow token)
    {
        ArgumentNullException.ThrowIfNull(token);
        double? value = token.TrustedValueUsd;
        double? liquidity = token.UsableLiquidityUsd;
        if (value == null || liquidity == null || value.Value <= 0)
        {
            return null;
        }

        return liquidity.Value / value.Value;
    }

    /// <summary>Link to the token page.</summary>
    public static string TokenHref(TokenStateRow token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return "/token/" + Uri.EscapeDataString(token.Mint);
    }
}
