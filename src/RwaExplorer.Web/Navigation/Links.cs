namespace RwaExplorer.Web.Navigation;

/// <summary>URLs of the site's detail pages and of the external pages they link to. Ids are always escaped.</summary>
public static class Links
{
    public static string Token(string mint)
    {
        return "/token/" + Uri.EscapeDataString(mint);
    }

    public static string Rwa(string rwaId)
    {
        return "/rwa/" + Uri.EscapeDataString(rwaId);
    }

    public static string Issuer(string issuerId)
    {
        return "/issuer/" + Uri.EscapeDataString(issuerId);
    }

    /// <summary>The RWA's row in the RWA × issuer matrix.</summary>
    public static string MatrixRow(string rwaId)
    {
        return "/matrix#rwa-" + Uri.EscapeDataString(rwaId);
    }

    /// <summary>Token list filtered by one parameter: "issuer", "rwa", "type", "class" or "q".</summary>
    public static string Tokens(string parameter, string value)
    {
        return "/tokens?" + parameter + "=" + Uri.EscapeDataString(value);
    }

    public static string Solscan(string mint)
    {
        return "https://solscan.io/token/" + Uri.EscapeDataString(mint);
    }

    /// <summary>Jupiter swap page buying the token with SOL (wrapped SOL mint).</summary>
    public static string Jupiter(string mint)
    {
        return "https://jup.ag/swap?buy=" + Uri.EscapeDataString(mint) + "&sell=So11111111111111111111111111111111111111112";
    }

    /// <summary>The token's CoinGecko page when it has a coin id, otherwise its GeckoTerminal page (onchain data).</summary>
    public static string CoinGecko(string? coinId, string mint)
    {
        if (!string.IsNullOrWhiteSpace(coinId))
        {
            return "https://www.coingecko.com/en/coins/" + Uri.EscapeDataString(coinId);
        }

        return "https://www.geckoterminal.com/solana/tokens/" + Uri.EscapeDataString(mint);
    }

    public static string GeckoTerminalPool(string poolAddress)
    {
        return "https://www.geckoterminal.com/solana/pools/" + Uri.EscapeDataString(poolAddress);
    }
}
