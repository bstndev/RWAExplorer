using System.Globalization;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Web.Models;

namespace RwaExplorer.Web.Formatting;

/// <summary>
/// Key facts of the RWA × issuer market, shown on the dashboard and linking to the matrix, written from <see cref="MatrixFacts"/> (whole market, no filter).
/// Every number comes from the facts; a sentence whose numbers are missing is left out rather than guessed.
/// </summary>
public static class MatrixInsights
{
    /// <summary>The spotlight RWA is picked among this many largest multi-issuer RWAs (by verified value).</summary>
    public const int SpotlightCandidates = 5;

    /// <summary>Share of the DEX liquidity above which one version is said to dominate an RWA.</summary>
    public const double DominantShare = 0.8;

    public static IReadOnlyList<MatrixInsight> Build(MatrixFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var insights = new List<MatrixInsight>();
        if (facts.RwaCount == 0)
        {
            return insights;
        }

        insights.Add(Coverage(facts));

        MultiIssuerRwaFact? spotlight = Spotlight(facts);
        if (spotlight != null)
        {
            insights.Add(SpotlightSentence(spotlight));
        }

        MatrixInsight? dominance = Dominance(facts);
        if (dominance != null)
        {
            insights.Add(dominance);
        }

        return insights;
    }

    /// <summary>"39 of 47 RWAs exist in 2+ versions on Solana, from different issuers."</summary>
    public static MatrixInsight Coverage(MatrixFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        string rwas = DisplayFormat.Count(facts.RwaCount) + (facts.RwaCount == 1 ? " RWA" : " RWAs");
        if (facts.MultiIssuerRwaCount == 0)
        {
            return new MatrixInsight("None of the " + rwas + " on Solana is tokenized by more than one issuer.", "/matrix");
        }

        string verb = facts.MultiIssuerRwaCount == 1 ? " exists" : " exist";
        string text = DisplayFormat.Count(facts.MultiIssuerRwaCount) + " of " + rwas + verb
            + " in 2+ versions on Solana, from different issuers.";
        return new MatrixInsight(text, MatrixQuery.Url(new MatrixFilter { MultiIssuerOnly = true }));
    }

    /// <summary>
    /// The most telling multi-issuer RWA: among the <see cref="SpotlightCandidates"/> largest ones whose liquidity is
    /// known for 2 or more versions, the one where a single version holds the largest share of the DEX liquidity.
    /// Ties go to the larger RWA. Null when no RWA qualifies.
    /// </summary>
    public static MultiIssuerRwaFact? Spotlight(MatrixFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        MultiIssuerRwaFact? best = null;
        int candidates = 0;
        foreach (MultiIssuerRwaFact fact in facts.MultiIssuerRwas)
        {
            if (!HasLiquiditySplit(fact))
            {
                continue;
            }

            if (best == null || fact.MostLiquidShare!.Value > best.MostLiquidShare!.Value)
            {
                best = fact;
            }

            candidates++;
            if (candidates == SpotlightCandidates)
            {
                break;
            }
        }

        return best;
    }

    /// <summary>"For NVIDIA, 1 of 4 versions holds 92.3% of the DEX liquidity (NVDAx)."</summary>
    public static MatrixInsight SpotlightSentence(MultiIssuerRwaFact fact)
    {
        ArgumentNullException.ThrowIfNull(fact);
        string text = "For " + fact.RwaName + ", 1 of " + DisplayFormat.Count(fact.VersionCount)
            + " versions holds " + DisplayFormat.Ratio(fact.MostLiquidShare) + " of the DEX liquidity on Solana";
        if (fact.MostLiquid != null)
        {
            text += " (" + fact.MostLiquid.Label + ")";
        }

        return new MatrixInsight(text + ".", RowHref(fact.RwaId));
    }

    /// <summary>
    /// "In 30 of 36 RWAs traded in 2+ versions, one version holds 80% or more of the DEX liquidity."
    /// Null when no multi-issuer RWA has known liquidity for 2 or more versions.
    /// </summary>
    public static MatrixInsight? Dominance(MatrixFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        List<MultiIssuerRwaFact> split = facts.MultiIssuerRwas.Where(HasLiquiditySplit).ToList();
        if (split.Count == 0)
        {
            return null;
        }

        int dominated = split.Count(f => f.MostLiquidShare!.Value >= DominantShare);
        string text = "In " + DisplayFormat.Count(dominated) + " of " + DisplayFormat.Count(split.Count)
            + " RWAs traded in 2+ versions, one version holds " + Percent(DominantShare)
            + " or more of the DEX liquidity.";
        return new MatrixInsight(text, MatrixQuery.Url(new MatrixFilter { MultiIssuerOnly = true }));
    }

    /// <summary>Link to the row of an RWA in the unfiltered matrix: "/matrix#rwa-nvidia".</summary>
    public static string RowHref(string rwaId)
    {
        return "/matrix#" + RowId(rwaId);
    }

    /// <summary>HTML id of the row of an RWA: "rwa-nvidia".</summary>
    public static string RowId(string rwaId)
    {
        return "rwa-" + rwaId;
    }

    private static bool HasLiquiditySplit(MultiIssuerRwaFact fact)
    {
        return fact.VersionsWithLiquidityData >= 2 && fact.MostLiquidShare != null;
    }

    private static string Percent(double fraction)
    {
        return (fraction * 100).ToString("0", CultureInfo.InvariantCulture) + "%";
    }
}

/// <summary>Texts of one matrix cell: what it shows and its tooltip.</summary>
public static class MatrixCellText
{
    /// <summary>Short text in the cell: the main token's symbol.</summary>
    public static string Label(MatrixCell cell)
    {
        ArgumentNullException.ThrowIfNull(cell);
        return cell.Main.Label;
    }

    /// <summary>
    /// Tooltip, one line per fact, one block per token (main token first):
    /// "NVDAx · xStocks / Value: $12.3M / Liquidity: $1.2M (Tradable) / 24h volume: $310.0k".
    /// </summary>
    public static string Tooltip(MatrixCell cell, string issuerName)
    {
        ArgumentNullException.ThrowIfNull(cell);
        var blocks = new List<string>();
        foreach (TokenStateRow token in cell.Tokens)
        {
            blocks.Add(TokenBlock(token, issuerName));
        }

        string text = string.Join("\n\n", blocks);
        if (cell.TokenCount > 1)
        {
            text = DisplayFormat.Count(cell.TokenCount) + " tokens; the colour is the first one's.\n\n" + text;
        }

        return text;
    }

    /// <summary>
    /// Tooltip of a cell within its row: the cell's tooltip, preceded, when the RWA has other versions, by the share
    /// of the RWA's DEX liquidity the cell holds: "Holds 62.0% of NVIDIA's DEX liquidity on Solana: the most liquid version."
    /// </summary>
    public static string Tooltip(MatrixRow row, MatrixCell cell, string issuerName)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(cell);
        string text = Tooltip(cell, issuerName);
        if (row.TokenCount <= cell.TokenCount)
        {
            return text;
        }

        string? line = null;
        double? share = row.LiquidityShare(cell);
        if (share != null)
        {
            line = "Holds " + DisplayFormat.Ratio(share) + " of " + row.RwaName + "'s DEX liquidity on Solana";
        }

        if (row.IsMostLiquid(cell))
        {
            if (line == null)
            {
                line = "The most liquid version of " + row.RwaName + ".";
            }
            else
            {
                line += ": the most liquid version.";
            }
        }
        else if (line != null)
        {
            line += ".";
        }

        if (line == null)
        {
            return text;
        }

        return line + "\n\n" + text;
    }

    private static string TokenBlock(TokenStateRow token, string issuerName)
    {
        string value = DisplayFormat.Usd(token.TrustedValueUsd);
        if (token.TrustedValueUsd == null && token.SolanaValueUsd != null)
        {
            value += " (unverified)";
        }

        double? volume = token.Volume24hUsd;
        if (volume != null && volume.Value < 0)
        {
            volume = null;
        }

        string lines = token.Label + " · " + issuerName
            + "\nValue: " + value
            + "\nLiquidity: " + DisplayFormat.Usd(token.UsableLiquidityUsd) + " (" + LiquidityText.Label(token.LiquidityClass) + ")"
            + "\n24h volume: " + DisplayFormat.Usd(volume);
        if (token.PriceAnomaly)
        {
            lines += "\nOnchain price far from the reference price";
        }

        return lines;
    }
}
