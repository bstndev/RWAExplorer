using RwaExplorer.Core.Domain;

namespace RwaExplorer.Core.Analytics;

/// <summary>Filters of the RWA × issuer matrix. A null or blank value, or false, means "no filter".</summary>
public sealed record MatrixFilter
{
    /// <summary>No filter: every RWA and every issuer.</summary>
    public static MatrixFilter None { get; } = new MatrixFilter();

    /// <summary>
    /// Keep only the RWAs of these asset types (case-insensitive; an RWA matches any of them). Empty: every type.
    /// </summary>
    public IReadOnlyList<string> AssetTypes { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Compare these issuers: only their columns are shown, and only the RWAs that at least one of them tokenizes
    /// on Solana. Empty: every issuer. Blank ids are ignored.
    /// </summary>
    public IReadOnlyList<string> IssuerIds { get; init; } = Array.Empty<string>();

    /// <summary>Keep only the RWAs that exist in versions from 2 or more different (known) issuers.</summary>
    public bool MultiIssuerOnly { get; init; }

    /// <summary>
    /// Keep only the RWAs with at least one shown cell of these liquidity classes (the class of the cell's main
    /// token, its colour). The other cells of those rows stay, so the alternatives remain visible. Empty: every class.
    /// </summary>
    public IReadOnlyList<LiquidityClass> LiquidityClasses { get; init; } = Array.Empty<LiquidityClass>();

    /// <summary>The issuer ids to compare: trimmed, without blanks or duplicates, in the order given.</summary>
    public IReadOnlyList<string> SelectedIssuers()
    {
        if (IssuerIds == null)
        {
            return Array.Empty<string>();
        }

        return IssuerIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>True when this liquidity class is selected, or when no class is (no filter).</summary>
    public bool MatchesLiquidity(LiquidityClass liquidityClass)
    {
        if (!FiltersLiquidity)
        {
            return true;
        }

        return LiquidityClasses.Contains(liquidityClass);
    }

    /// <summary>True when the liquidity filter is on (at least one class selected).</summary>
    public bool FiltersLiquidity
    {
        get { return LiquidityClasses != null && LiquidityClasses.Count > 0; }
    }
}

/// <summary>A column of the matrix: one issuer, with its totals over the rows shown.</summary>
/// <param name="IssuerId">Issuer id, or <see cref="MarketAggregator.UnknownKey"/> for tokens without a known issuer.</param>
/// <param name="ValueUsd">Sum of the verified values of the issuer's tokens; null when none is verified.</param>
/// <param name="LiquidityUsd">Sum of the known DEX liquidity of the issuer's tokens; null when none is known.</param>
public sealed record MatrixColumn(
    string IssuerId,
    string IssuerName,
    int RwaCount,
    int TokenCount,
    double? ValueUsd,
    double? LiquidityUsd);

/// <summary>
/// The token(s) of one issuer for one RWA. An issuer can have several tokens for the same RWA:
/// <see cref="Tokens"/> holds all of them, main token first (largest verified value, then largest liquidity,
/// then smallest token id). Never empty when built by <see cref="MatrixBuilder"/>.
/// </summary>
public sealed record MatrixCell(string IssuerId, IReadOnlyList<TokenStateRow> Tokens)
{
    /// <summary>The token that represents the cell (first of <see cref="Tokens"/>).</summary>
    public TokenStateRow Main
    {
        get { return Tokens[0]; }
    }

    public int TokenCount
    {
        get { return Tokens.Count; }
    }

    /// <summary>Sum of the verified values; null when no token of the cell has a verified value.</summary>
    public double? ValueUsd
    {
        get { return Numbers.SumOrNull(Tokens.Select(t => t.TrustedValueUsd)); }
    }

    /// <summary>Sum of the known DEX liquidity; null when no token of the cell has a known liquidity.</summary>
    public double? LiquidityUsd
    {
        get { return Numbers.SumOrNull(Tokens.Select(t => t.UsableLiquidityUsd)); }
    }

    /// <summary>Liquidity class of the main token (the colour of the cell).</summary>
    public LiquidityClass LiquidityClass
    {
        get { return Main.LiquidityClass; }
    }

    /// <summary>True when a token of the cell has an onchain price far from its reference price.</summary>
    public bool HasPriceAnomaly
    {
        get { return Tokens.Any(t => t.PriceAnomaly); }
    }

    /// <summary>True when a token of the cell has no verified value (left out of <see cref="ValueUsd"/>).</summary>
    public bool HasUnverifiedValue
    {
        get { return Tokens.Any(t => t.TrustedValueUsd == null); }
    }
}

/// <summary>A row of the matrix: one RWA.</summary>
/// <param name="IssuerCount">Number of different known issuers of the RWA on Solana.</param>
/// <param name="ValueUsd">Sum of the verified values of the RWA's tokens; null when none is verified.</param>
/// <param name="LiquidityUsd">Sum of the known DEX liquidity of the RWA's tokens; null when none is known.</param>
/// <param name="Cells">One entry per column of the matrix, in the same order; null where the issuer has no token.</param>
/// <param name="MostLiquidIssuerId">
/// Issuer (column key) whose version(s) hold the most DEX liquidity of the RWA, among all its issuers, shown or not.
/// Null when the RWA has a single issuer, when no liquidity is known, or on a tie.
/// </param>
public sealed record MatrixRow(
    string RwaId,
    string RwaName,
    string RwaSymbol,
    string? AssetType,
    int IssuerCount,
    int TokenCount,
    double? ValueUsd,
    double? LiquidityUsd,
    IReadOnlyList<MatrixCell?> Cells,
    string? MostLiquidIssuerId)
{
    /// <summary>True when the cell holds the most liquid version of the RWA.</summary>
    public bool IsMostLiquid(MatrixCell cell)
    {
        ArgumentNullException.ThrowIfNull(cell);
        return MostLiquidIssuerId != null && cell.IssuerId == MostLiquidIssuerId;
    }

    /// <summary>
    /// Share (0 to 1) of the RWA's known DEX liquidity on Solana held by the cell; null when either is unknown
    /// or the RWA's total is 0.
    /// </summary>
    public double? LiquidityShare(MatrixCell cell)
    {
        ArgumentNullException.ThrowIfNull(cell);
        double? cellLiquidity = cell.LiquidityUsd;
        if (cellLiquidity == null || LiquidityUsd == null || LiquidityUsd.Value <= 0)
        {
            return null;
        }

        return cellLiquidity.Value / LiquidityUsd.Value;
    }

    /// <summary>The cell of an issuer, or null when the issuer has no token for this RWA.</summary>
    public MatrixCell? CellFor(string issuerId)
    {
        return Cells.FirstOrDefault(c => c != null && c.IssuerId == issuerId);
    }
}

/// <summary>An RWA available from 2 or more issuers, and how its DEX liquidity is split between its versions.</summary>
/// <param name="VersionCount">Number of Solana tokens of the RWA.</param>
/// <param name="VersionsWithLiquidityData">Tokens whose DEX liquidity is known.</param>
/// <param name="MostLiquid">The token with the most DEX liquidity; null when no liquidity is known.</param>
/// <param name="TotalLiquidityUsd">Sum of the known DEX liquidity of the versions; null when none is known.</param>
/// <param name="MostLiquidShare">
/// Share (0 to 1) of the known DEX liquidity held by <paramref name="MostLiquid"/>; null when the total is unknown or 0.
/// </param>
public sealed record MultiIssuerRwaFact(
    string RwaId,
    string RwaName,
    int IssuerCount,
    int VersionCount,
    int VersionsWithLiquidityData,
    TokenStateRow? MostLiquid,
    double? MostLiquidUsd,
    double? TotalLiquidityUsd,
    double? MostLiquidShare);

/// <summary>Numbers behind the headline sentences of the matrix, over the whole market (filters do not apply).</summary>
/// <param name="MultiIssuerRwas">One entry per multi-issuer RWA, largest verified value first, then by RWA id.</param>
public sealed record MatrixFacts(
    int RwaCount,
    int MultiIssuerRwaCount,
    IReadOnlyList<MultiIssuerRwaFact> MultiIssuerRwas);

/// <summary>The RWA × issuer matrix of Solana tokens.</summary>
/// <param name="Columns">Issuers with at least one token in the rows shown (only the selected ones when the filter names
/// issuers): most RWAs first, then largest verified value, then by id; the column of tokens without a known issuer,
/// if any, comes last.</param>
/// <param name="Rows">RWAs kept by the filter: largest verified value first, then by id.</param>
public sealed record RwaIssuerMatrix(
    IReadOnlyList<MatrixColumn> Columns,
    IReadOnlyList<MatrixRow> Rows,
    MatrixFacts Facts,
    MatrixFilter Filter);

/// <summary>
/// Builds the RWA × issuer matrix from the latest state of each Solana token. Pure and deterministic.
/// Rules: only verified values (Ok or Capped) enter value totals; unknown values give null, never 0;
/// every list is sorted by value (largest first, unknown last) then by id, so equal inputs give the same order.
/// </summary>
public static class MatrixBuilder
{
    /// <summary>Column name of the tokens whose issuer is not known.</summary>
    public const string UnknownIssuerName = "Unknown issuer";

    public static RwaIssuerMatrix Build(IEnumerable<TokenStateRow> tokens, MatrixFilter filter)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(filter);
        List<TokenStateRow> all = tokens.ToList();

        var issuers = new HashSet<string>(filter.SelectedIssuers(), StringComparer.Ordinal);

        List<List<TokenStateRow>> rwas = all
            .GroupBy(t => t.RwaId, StringComparer.Ordinal)
            .Select(g => g.ToList())
            .Where(g => Keep(g, filter, issuers))
            .ToList();

        List<MatrixColumn> columns = BuildColumns(rwas.SelectMany(g => g).Where(t => IsShown(t, issuers)));
        List<MatrixRow> rows = rwas
            .Select(g => BuildRow(g, columns))
            .OrderBy(r => r.ValueUsd == null ? 1 : 0)
            .ThenByDescending(r => r.ValueUsd ?? 0)
            .ThenBy(r => r.RwaId, StringComparer.Ordinal)
            .ToList();

        return new RwaIssuerMatrix(columns, rows, Facts(all), filter);
    }

    /// <summary>Headline numbers over every token given (no filter).</summary>
    public static MatrixFacts Facts(IEnumerable<TokenStateRow> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);

        List<List<TokenStateRow>> rwas = tokens
            .GroupBy(t => t.RwaId, StringComparer.Ordinal)
            .Select(g => g.ToList())
            .ToList();

        List<MultiIssuerRwaFact> multi = rwas
            .Where(g => KnownIssuerCount(g) >= 2)
            .Select(g => new
            {
                Fact = BuildFact(g),
                ValueUsd = Numbers.SumOrNull(g.Select(t => t.TrustedValueUsd)),
            })
            .OrderBy(x => x.ValueUsd == null ? 1 : 0)
            .ThenByDescending(x => x.ValueUsd ?? 0)
            .ThenBy(x => x.Fact.RwaId, StringComparer.Ordinal)
            .Select(x => x.Fact)
            .ToList();

        return new MatrixFacts(rwas.Count, multi.Count, multi);
    }

    private static bool Keep(List<TokenStateRow> rwaTokens, MatrixFilter filter, HashSet<string> issuers)
    {
        List<string> wantedTypes = filter.AssetTypes
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .ToList();
        if (wantedTypes.Count > 0)
        {
            string? assetType = rwaTokens[0].AssetType;
            if (!wantedTypes.Any(wanted => string.Equals(assetType, wanted, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
        }

        if (issuers.Count > 0 && !rwaTokens.Any(t => issuers.Contains(IssuerKey(t))))
        {
            return false;
        }

        if (filter.MultiIssuerOnly && KnownIssuerCount(rwaTokens) < 2)
        {
            return false;
        }

        if (filter.FiltersLiquidity)
        {
            // A cell takes the class of its main token: the same token decides here.
            bool anyMatch = rwaTokens
                .Where(t => IsShown(t, issuers))
                .GroupBy(IssuerKey, StringComparer.Ordinal)
                .Any(g => filter.MatchesLiquidity(MainFirst(g.ToList())[0].LiquidityClass));
            if (!anyMatch)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>True when the token's issuer has a column: every issuer when none is selected.</summary>
    private static bool IsShown(TokenStateRow token, HashSet<string> issuers)
    {
        return issuers.Count == 0 || issuers.Contains(IssuerKey(token));
    }

    private static List<MatrixColumn> BuildColumns(IEnumerable<TokenStateRow> tokens)
    {
        return tokens
            .GroupBy(IssuerKey, StringComparer.Ordinal)
            .Select(g => new MatrixColumn(
                g.Key,
                IssuerName(g),
                g.Select(t => t.RwaId).Distinct(StringComparer.Ordinal).Count(),
                g.Count(),
                Numbers.SumOrNull(g.Select(t => t.TrustedValueUsd)),
                Numbers.SumOrNull(g.Select(t => t.UsableLiquidityUsd))))
            .OrderBy(c => c.IssuerId == MarketAggregator.UnknownKey ? 1 : 0)
            .ThenByDescending(c => c.RwaCount)
            .ThenBy(c => c.ValueUsd == null ? 1 : 0)
            .ThenByDescending(c => c.ValueUsd ?? 0)
            .ThenBy(c => c.IssuerId, StringComparer.Ordinal)
            .ToList();
    }

    private static MatrixRow BuildRow(List<TokenStateRow> rwaTokens, List<MatrixColumn> columns)
    {
        var cells = new List<MatrixCell?>();
        foreach (MatrixColumn column in columns)
        {
            List<TokenStateRow> tokens = rwaTokens.Where(t => IssuerKey(t) == column.IssuerId).ToList();
            if (tokens.Count == 0)
            {
                cells.Add(null);
            }
            else
            {
                cells.Add(new MatrixCell(column.IssuerId, MainFirst(tokens)));
            }
        }

        TokenStateRow first = rwaTokens[0];
        return new MatrixRow(
            first.RwaId,
            first.RwaName,
            first.RwaSymbol,
            first.AssetType,
            KnownIssuerCount(rwaTokens),
            rwaTokens.Count,
            Numbers.SumOrNull(rwaTokens.Select(t => t.TrustedValueUsd)),
            Numbers.SumOrNull(rwaTokens.Select(t => t.UsableLiquidityUsd)),
            cells,
            MostLiquidIssuer(rwaTokens));
    }

    /// <summary>
    /// The issuer whose tokens hold the most known DEX liquidity of the RWA; null with a single issuer,
    /// without any known liquidity above 0, or when two issuers tie.
    /// </summary>
    private static string? MostLiquidIssuer(List<TokenStateRow> rwaTokens)
    {
        var issuers = rwaTokens
            .GroupBy(IssuerKey, StringComparer.Ordinal)
            .Select(g => new { IssuerId = g.Key, LiquidityUsd = Numbers.SumOrNull(g.Select(t => t.UsableLiquidityUsd)) })
            .ToList();
        if (issuers.Count < 2)
        {
            return null;
        }

        var liquid = issuers
            .Where(x => x.LiquidityUsd != null && x.LiquidityUsd.Value > 0)
            .OrderByDescending(x => x.LiquidityUsd!.Value)
            .ToList();
        if (liquid.Count == 0)
        {
            return null;
        }

        if (liquid.Count > 1 && liquid[1].LiquidityUsd!.Value == liquid[0].LiquidityUsd!.Value)
        {
            return null;
        }

        return liquid[0].IssuerId;
    }

    private static MultiIssuerRwaFact BuildFact(List<TokenStateRow> rwaTokens)
    {
        List<TokenStateRow> withLiquidity = rwaTokens
            .Where(t => t.UsableLiquidityUsd != null)
            .OrderByDescending(t => t.UsableLiquidityUsd!.Value)
            .ThenBy(t => t.TokenId)
            .ToList();

        TokenStateRow? mostLiquid = withLiquidity.FirstOrDefault();
        double? mostLiquidUsd = null;
        if (mostLiquid != null)
        {
            mostLiquidUsd = mostLiquid.UsableLiquidityUsd;
        }

        double? total = Numbers.SumOrNull(withLiquidity.Select(t => t.UsableLiquidityUsd));
        double? share = null;
        if (total != null && total.Value > 0 && mostLiquidUsd != null)
        {
            share = mostLiquidUsd.Value / total.Value;
        }

        TokenStateRow first = rwaTokens[0];
        return new MultiIssuerRwaFact(
            first.RwaId,
            first.RwaName,
            KnownIssuerCount(rwaTokens),
            rwaTokens.Count,
            withLiquidity.Count,
            mostLiquid,
            mostLiquidUsd,
            total,
            share);
    }

    /// <summary>Main token first: largest verified value, then largest liquidity (unknown last), then smallest id.</summary>
    private static List<TokenStateRow> MainFirst(List<TokenStateRow> tokens)
    {
        return tokens
            .OrderBy(t => t.TrustedValueUsd == null ? 1 : 0)
            .ThenByDescending(t => t.TrustedValueUsd ?? 0)
            .ThenBy(t => t.UsableLiquidityUsd == null ? 1 : 0)
            .ThenByDescending(t => t.UsableLiquidityUsd ?? 0)
            .ThenBy(t => t.TokenId)
            .ToList();
    }

    private static int KnownIssuerCount(List<TokenStateRow> rwaTokens)
    {
        return rwaTokens
            .Where(t => !string.IsNullOrWhiteSpace(t.IssuerId))
            .Select(t => t.IssuerId)
            .Distinct(StringComparer.Ordinal)
            .Count();
    }

    private static string IssuerKey(TokenStateRow token)
    {
        if (string.IsNullOrWhiteSpace(token.IssuerId))
        {
            return MarketAggregator.UnknownKey;
        }

        return token.IssuerId;
    }

    private static string IssuerName(IEnumerable<TokenStateRow> issuerTokens)
    {
        string? name = issuerTokens
            .Select(t => t.IssuerName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .OrderBy(n => n, StringComparer.Ordinal)
            .FirstOrDefault();
        if (name != null)
        {
            return name;
        }

        string key = IssuerKey(issuerTokens.First());
        if (key == MarketAggregator.UnknownKey)
        {
            return UnknownIssuerName;
        }

        return key;
    }
}
