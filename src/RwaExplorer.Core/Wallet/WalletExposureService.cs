namespace RwaExplorer.Core.Wallet;

/// <summary>
/// Matches the balances of a wallet against the Solana RWA catalog and sums the exposure. Pure and deterministic.
/// <list type="bullet">
/// <item>Mints are matched exactly (ordinal): base58 is case-sensitive, so two mints differing only by case are different tokens.</item>
/// <item>Position value = amount × reference price of the latest snapshot; when that is not available, the USD value
/// reported by the wallet API; otherwise null. A missing value is never counted as 0.</item>
/// <item>Missing, negative, NaN or infinite numbers count as absent. Holdings with an amount of 0 are ignored.</item>
/// <item>Lists are sorted by value (largest first, unknown last), then by mint or key, so equal inputs give the same order.</item>
/// </list>
/// </summary>
public static class WalletExposureService
{
    /// <summary>Key of the group of positions whose asset type or issuer is not known.</summary>
    public const string UnknownKey = "unknown";

    /// <summary>Most "other tokens" listed individually.</summary>
    public const int OtherTokensTopCount = 50;

    /// <summary>
    /// Other tokens worth less than this (USD), or of unknown value, are not listed: airdropped spam and dust would
    /// bury the real holdings. They still count in <see cref="WalletOtherTokens.Count"/> and in the totals.
    /// </summary>
    public const double SmallBalanceUsd = 1;

    /// <param name="holdings">Balances of the wallet, one per mint (later duplicates of a mint are ignored).</param>
    /// <param name="rwaTokens">Known Solana RWA tokens; only those whose mint is held are used.</param>
    public static WalletExposure Compute(IEnumerable<WalletHolding> holdings, IEnumerable<WalletRwaToken> rwaTokens)
    {
        ArgumentNullException.ThrowIfNull(holdings);
        ArgumentNullException.ThrowIfNull(rwaTokens);

        var catalog = new Dictionary<string, WalletRwaToken>(StringComparer.Ordinal);
        foreach (WalletRwaToken token in rwaTokens)
        {
            catalog.TryAdd(token.Mint, token);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var positions = new List<WalletRwaPosition>();
        var others = new List<WalletOtherToken>();
        foreach (WalletHolding holding in holdings)
        {
            if (string.IsNullOrEmpty(holding.Mint) || !seen.Add(holding.Mint))
            {
                continue;
            }

            double? amount = NonNegative(holding.Amount);
            if (amount != null && amount.Value == 0)
            {
                continue;
            }

            double? walletValue = WalletApiValue(holding, amount);
            WalletRwaToken rwa;
            if (catalog.TryGetValue(holding.Mint, out rwa))
            {
                positions.Add(Position(rwa, amount, walletValue));
            }
            else
            {
                others.Add(new WalletOtherToken(holding.Mint, holding.Symbol, holding.Name, amount, walletValue));
            }
        }

        List<WalletRwaPosition> sortedPositions = positions
            .OrderBy(p => p.ValueUsd == null ? 1 : 0)
            .ThenByDescending(p => p.ValueUsd ?? 0)
            .ThenBy(p => p.Mint, StringComparer.Ordinal)
            .ToList();

        double? rwaValue = 0;
        int withoutValue = 0;
        if (sortedPositions.Count > 0)
        {
            rwaValue = SumKnown(sortedPositions.Select(p => p.ValueUsd));
            withoutValue = sortedPositions.Count(p => p.ValueUsd == null);
        }

        WalletOtherTokens otherTokens = Others(others);
        double? walletTotal = WalletTotal(sortedPositions.Count > 0 ? rwaValue : null, otherTokens.ValueUsd);
        double? rwaShare = null;
        if (rwaValue != null && walletTotal != null && walletTotal.Value > 0)
        {
            rwaShare = rwaValue.Value / walletTotal.Value;
        }

        int rwaCount = sortedPositions.Select(p => p.RwaId).Distinct(StringComparer.Ordinal).Count();
        int issuerCount = sortedPositions
            .Where(p => !string.IsNullOrWhiteSpace(p.IssuerId))
            .Select(p => p.IssuerId)
            .Distinct(StringComparer.Ordinal)
            .Count();

        List<WalletGroup> byAssetType = Groups(sortedPositions, p => KeyOrUnknown(p.AssetType), p => null, rwaValue);
        List<WalletGroup> byIssuer = Groups(sortedPositions, p => KeyOrUnknown(p.IssuerId), p => p.IssuerName, rwaValue);

        return new WalletExposure(
            sortedPositions, rwaCount, issuerCount, sortedPositions.Count, rwaValue, withoutValue,
            walletTotal, rwaShare, byAssetType, byIssuer, otherTokens);
    }

    private static WalletRwaPosition Position(WalletRwaToken rwa, double? amount, double? walletValue)
    {
        double? price = NonNegative(rwa.PriceUsd);
        double? value = null;
        PositionValueSource source = PositionValueSource.None;
        if (price != null && amount != null)
        {
            value = amount.Value * price.Value;
            source = PositionValueSource.ReferencePrice;
        }
        else if (walletValue != null)
        {
            value = walletValue;
            price = null;
            source = PositionValueSource.WalletApi;
        }
        else
        {
            price = null;
        }

        double? liquidity = NonNegative(rwa.LiquidityUsd);
        double? poolShare = null;
        if (value != null && liquidity != null && liquidity.Value > 0)
        {
            poolShare = value.Value / liquidity.Value;
        }

        return new WalletRwaPosition(
            rwa.TokenId, rwa.Mint, rwa.Symbol, rwa.Name, rwa.RwaId, rwa.RwaName, rwa.RwaSymbol, rwa.AssetType,
            rwa.IssuerId, rwa.IssuerName, amount, price, value, source, liquidity, rwa.LiquidityClass, poolShare);
    }

    /// <summary>The value reported by the wallet API, or amount × price reported with it.</summary>
    private static double? WalletApiValue(WalletHolding holding, double? amount)
    {
        double? value = NonNegative(holding.ValueUsd);
        if (value != null)
        {
            return value;
        }

        double? price = NonNegative(holding.PriceUsd);
        if (price != null && amount != null)
        {
            return amount.Value * price.Value;
        }

        return null;
    }

    private static WalletOtherTokens Others(List<WalletOtherToken> others)
    {
        List<WalletOtherToken> sorted = others
            .OrderBy(o => o.ValueUsd == null ? 1 : 0)
            .ThenByDescending(o => o.ValueUsd ?? 0)
            .ThenBy(o => o.Mint, StringComparer.Ordinal)
            .ToList();

        double? value = SumKnown(sorted.Select(o => o.ValueUsd));
        int withoutValue = sorted.Count(o => o.ValueUsd == null);
        List<WalletOtherToken> listable = sorted
            .Where(o => o.ValueUsd != null && o.ValueUsd.Value >= SmallBalanceUsd)
            .ToList();
        List<WalletOtherToken> top = listable.Take(OtherTokensTopCount).ToList();
        return new WalletOtherTokens(sorted.Count, value, withoutValue, sorted.Count - listable.Count, top);
    }

    private static double? WalletTotal(double? rwaValue, double? otherValue)
    {
        if (rwaValue == null && otherValue == null)
        {
            return null;
        }

        return (rwaValue ?? 0) + (otherValue ?? 0);
    }

    private static List<WalletGroup> Groups(
        List<WalletRwaPosition> positions,
        Func<WalletRwaPosition, string> keyOf,
        Func<WalletRwaPosition, string?> nameOf,
        double? rwaValue)
    {
        var groups = new List<WalletGroup>();
        foreach (IGrouping<string, WalletRwaPosition> group in positions.GroupBy(keyOf, StringComparer.Ordinal))
        {
            string? name = group.Select(nameOf).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
            double? value = SumKnown(group.Select(p => p.ValueUsd));
            double? share = null;
            if (value != null && rwaValue != null && rwaValue.Value > 0)
            {
                share = value.Value / rwaValue.Value;
            }

            groups.Add(new WalletGroup(group.Key, name, group.Count(), value, share));
        }

        return groups
            .OrderBy(g => g.ValueUsd == null ? 1 : 0)
            .ThenByDescending(g => g.ValueUsd ?? 0)
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Sum of the known values; null when none is known.</summary>
    private static double? SumKnown(IEnumerable<double?> values)
    {
        double sum = 0;
        bool any = false;
        foreach (double? value in values)
        {
            if (value != null)
            {
                sum += value.Value;
                any = true;
            }
        }

        if (!any)
        {
            return null;
        }

        return sum;
    }

    private static double? NonNegative(double? value)
    {
        if (value == null)
        {
            return null;
        }

        double v = value.Value;
        if (v >= 0 && double.IsFinite(v))
        {
            return v;
        }

        return null;
    }

    private static string KeyOrUnknown(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return UnknownKey;
        }

        return key;
    }
}
