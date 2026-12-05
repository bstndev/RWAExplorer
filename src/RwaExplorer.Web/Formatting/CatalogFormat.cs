using System.Globalization;
using RwaExplorer.Core.Analytics;

namespace RwaExplorer.Web.Formatting;

/// <summary>Formats specific to the token, RWA and issuer pages. Missing numbers are "n/a", like <see cref="DisplayFormat"/>.</summary>
public static class CatalogFormat
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>
    /// A unit price, precise enough to compare versions: "$181.23", "$4,215.80", "$0.4210", "$0.000012".
    /// Unlike <see cref="DisplayFormat.Usd"/>, it never abbreviates (k, M).
    /// </summary>
    public static string Price(double? value)
    {
        if (value == null || !double.IsFinite(value.Value))
        {
            return DisplayFormat.NotAvailable;
        }

        double price = value.Value;
        double abs = Math.Abs(price);
        string sign = price < 0 ? "-" : "";
        if (abs == 0)
        {
            return "$0";
        }

        if (abs >= 1)
        {
            return sign + "$" + abs.ToString("#,0.00", Invariant);
        }

        if (abs >= 0.0001)
        {
            return sign + "$" + abs.ToString("0.0000", Invariant);
        }

        return sign + "$" + abs.ToString("0.##########", Invariant);
    }

    /// <summary>A deviation given as a fraction, signed: 0.012 → "+1.2%", -0.004 → "-0.4%".</summary>
    public static string Deviation(double? fraction)
    {
        if (fraction == null || !double.IsFinite(fraction.Value))
        {
            return DisplayFormat.NotAvailable;
        }

        return DisplayFormat.Change(fraction.Value * 100);
    }

    /// <summary>
    /// CSS class of a change in percent: "is-pos", "is-neg" or "" (zero or unknown). Rounded like
    /// <see cref="DisplayFormat.Change"/>, so a change shown as "0.0%" is never coloured.
    /// </summary>
    public static string DeltaClass(double? percent)
    {
        if (percent == null || !double.IsFinite(percent.Value))
        {
            return "";
        }

        double rounded = Math.Round(percent.Value, 1, MidpointRounding.AwayFromZero);
        if (rounded > 0)
        {
            return "is-pos";
        }

        if (rounded < 0)
        {
            return "is-neg";
        }

        return "";
    }

    /// <summary>
    /// Verified value of a group, or null when none of its tokens has one: a sum over nothing is unknown, not $0.
    /// </summary>
    public static double? VerifiedValue(MarketAggregate aggregate)
    {
        if (aggregate.TokenCount > aggregate.TokensWithoutTrustedValue)
        {
            return aggregate.ValueUsd;
        }

        return null;
    }

    /// <summary>DEX liquidity of a group, or null when none of its tokens has a known pool.</summary>
    public static double? KnownLiquidity(MarketAggregate aggregate)
    {
        if (aggregate.NoLiquidityDataCount < aggregate.TokenCount)
        {
            return aggregate.LiquidityUsd;
        }

        return null;
    }

    /// <summary>A long address shortened for tables: "Xsc9qv…x9qEh". Short values are returned as they are.</summary>
    public static string ShortAddress(string? address)
    {
        if (string.IsNullOrEmpty(address))
        {
            return DisplayFormat.NotAvailable;
        }

        if (address.Length <= 14)
        {
            return address;
        }

        return string.Concat(address.AsSpan(0, 6), "…", address.AsSpan(address.Length - 5));
    }

    /// <summary>Upper-cased symbol of a token ("nvdax" → "NVDAX"), or the fallback when there is none.</summary>
    public static string Symbol(string? symbol, string fallback)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return fallback;
        }

        return symbol.Trim().ToUpperInvariant();
    }

    /// <summary>
    /// Name of a quote asset from its mint, for the depth table. CoinGecko returns DEX addresses upper-cased,
    /// so the comparison ignores case. Unknown mints are shortened.
    /// </summary>
    public static string QuoteAsset(string? quoteAddress)
    {
        if (string.IsNullOrWhiteSpace(quoteAddress))
        {
            return DisplayFormat.NotAvailable;
        }

        if (string.Equals(quoteAddress, "EPjFWdd5AufqSSqeM2qN1xzybapC8G4wEGGkZwyTDt1v", StringComparison.OrdinalIgnoreCase))
        {
            return "USDC";
        }

        if (string.Equals(quoteAddress, "Es9vMFrzaCERmJfrF4H2FYD4KCoNkY11McCe8BenwNYB", StringComparison.OrdinalIgnoreCase))
        {
            return "USDT";
        }

        if (string.Equals(quoteAddress, "So11111111111111111111111111111111111111112", StringComparison.OrdinalIgnoreCase))
        {
            return "SOL";
        }

        return ShortAddress(quoteAddress);
    }
}
