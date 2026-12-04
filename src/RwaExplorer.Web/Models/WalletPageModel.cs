using RwaExplorer.Core.Domain;
using RwaExplorer.Core.Wallet;
using RwaExplorer.Web.Formatting;

namespace RwaExplorer.Web.Models;

/// <summary>"Wallet" configuration section.</summary>
public sealed class WalletOptions
{
    public const string SectionName = "Wallet";

    /// <summary>
    /// Public Solana wallets offered by the "Try with a sample wallet" button. Empty by default: the button is hidden.
    /// </summary>
    public List<string> SampleAddresses { get; set; } = new List<string>();
}

/// <summary>Display texts of one liquidity class, handed to the page script so badges match the server-rendered pages.</summary>
public sealed record LiquidityClassText(string Name, string Label, string CssClass, string Definition);

/// <summary>
/// The wallet page. The exposure itself is fetched by the browser from the wallet API: the page carries no address,
/// only what the script needs to render one.
/// </summary>
public sealed record WalletPageModel(IReadOnlyList<string> SampleAddresses, IReadOnlyList<LiquidityClassText> LiquidityClasses)
{
    public bool HasSamples
    {
        get { return SampleAddresses.Count > 0; }
    }

    /// <summary>Keeps the valid, distinct sample addresses (a typo in the configuration hides the entry, not the page).</summary>
    public static WalletPageModel Create(WalletOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var samples = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (options.SampleAddresses != null)
        {
            foreach (string candidate in options.SampleAddresses)
            {
                string? address = SolanaAddress.Normalize(candidate);
                if (address != null && seen.Add(address))
                {
                    samples.Add(address);
                }
            }
        }

        var classes = new List<LiquidityClassText>();
        foreach (LiquidityClass liquidityClass in Enum.GetValues<LiquidityClass>())
        {
            classes.Add(new LiquidityClassText(
                liquidityClass.ToString(),
                LiquidityText.Label(liquidityClass),
                LiquidityText.CssClass(liquidityClass),
                LiquidityText.Definition(liquidityClass)));
        }

        return new WalletPageModel(samples, classes);
    }
}
