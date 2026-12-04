using RwaExplorer.Core.Analytics;
using RwaExplorer.Web.Formatting;

namespace RwaExplorer.Web.Models;

/// <summary>Dashboard (first version, built in T6 to try the design system; completed in T7).</summary>
public sealed record HomeIndexModel(MarketSummary Summary)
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
                new KpiTileModel("RWAs", DisplayFormat.Count(t.RwaCount),
                    DisplayFormat.Count(Summary.MultiIssuerRwaCount) + " in 2+ versions on Solana", "/rwas"),
                new KpiTileModel("Issuers", DisplayFormat.Count(t.IssuerCount), "Issuing on Solana", "/issuers"),
                new KpiTileModel("Tokens", DisplayFormat.Count(t.TokenCount), "Solana mints", "/tokens"),
            };
        }
    }
}
