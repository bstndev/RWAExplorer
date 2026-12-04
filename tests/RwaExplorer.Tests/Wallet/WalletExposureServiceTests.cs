using RwaExplorer.Core.Domain;
using RwaExplorer.Core.Wallet;

namespace RwaExplorer.Tests.Wallet;

/// <summary>Synthetic balances only: the mints are real Solana RWA tokens, the amounts are invented.</summary>
public class WalletExposureServiceTests
{
    private const string PaxgMint = "5GgRAEmv8ZxF2PR5hY72Qs5x1bnQ6UK2RbTPoqJ3wSwW";
    private const string XautMint = "AymATz4TCL9sWNEEV9Kvyz45CHVhDZ6kUgjTJPzLpU9P";
    private const string StockMint = "Xsc9qvGR1efVDFGLrVsmkzv3qi45LTBjeUKSPmx9qEh";
    private const string UsdcMint = "EPjFWdd5AufqSSqeM2qN1xzybapC8G4wEGGkZwyTDt1v";
    private const string SolMint = "So11111111111111111111111111111111111111112";

    private static WalletRwaToken Paxg(double? price = 4_000, double? liquidity = 150_000)
    {
        return new WalletRwaToken(1, PaxgMint, "PAXG", "PAX Gold", "gold", "Gold", "xau", "commodity", "paxos", "Paxos",
            price, liquidity, LiquidityClass.Thin);
    }

    private static WalletRwaToken Xaut(double? price = 4_000, double? liquidity = 1_000_000)
    {
        return new WalletRwaToken(2, XautMint, "XAUt0", "Tether Gold", "gold", "Gold", "xau", "commodity", "tether", "Tether",
            price, liquidity, LiquidityClass.Tradable);
    }

    private static WalletRwaToken Stock(double? price = 200, double? liquidity = 50_000)
    {
        return new WalletRwaToken(3, StockMint, "NVDAx", "NVIDIA xStock", "nvidia", "NVIDIA", "nvda", "stock", "xstocks", "xStocks",
            price, liquidity, LiquidityClass.Illiquid);
    }

    private static WalletHolding Hold(string mint, double? amount, double? valueUsd = null, double? priceUsd = null)
    {
        return new WalletHolding(mint, amount, priceUsd, valueUsd, null, null);
    }

    private static readonly WalletRwaToken[] Catalog = new[] { Paxg(), Xaut(), Stock() };

    [Fact]
    public void Multi_issuer_wallet_is_matched_counted_and_broken_down()
    {
        var holdings = new[]
        {
            Hold(PaxgMint, 1, valueUsd: 3_990),
            Hold(XautMint, 0.5, valueUsd: 2_010),
            Hold(StockMint, 10, valueUsd: 2_100),
            Hold(UsdcMint, 1_000, valueUsd: 1_000),
            Hold(SolMint, 10, valueUsd: 1_500),
        };

        WalletExposure exposure = WalletExposureService.Compute(holdings, Catalog);

        Assert.True(exposure.HoldsRwa);
        Assert.Equal(3, exposure.TokenCount);
        Assert.Equal(2, exposure.RwaCount); // gold (two versions) + nvidia
        Assert.Equal(3, exposure.IssuerCount);

        // Values come from our reference prices, not from the wallet API.
        Assert.Equal(new[] { PaxgMint, XautMint, StockMint }, exposure.Positions.Select(p => p.Mint));
        Assert.Equal(new double?[] { 4_000, 2_000, 2_000 }, exposure.Positions.Select(p => p.ValueUsd));
        Assert.All(exposure.Positions, p => Assert.Equal(PositionValueSource.ReferencePrice, p.ValueSource));
        Assert.Equal(8_000, exposure.RwaValueUsd);
        Assert.Equal(0, exposure.PositionsWithoutValue);

        Assert.Equal(2, exposure.OtherTokens.Count);
        Assert.Equal(2_500, exposure.OtherTokens.ValueUsd);
        Assert.Equal(new[] { SolMint, UsdcMint }, exposure.OtherTokens.Top.Select(o => o.Mint));

        Assert.Equal(10_500, exposure.WalletValueUsd);
        Assert.Equal(8_000.0 / 10_500, exposure.RwaShare!.Value, 9);

        WalletGroup commodity = Assert.Single(exposure.ByAssetType, g => g.Key == "commodity");
        Assert.Equal(6_000, commodity.ValueUsd);
        Assert.Equal(0.75, commodity.Share!.Value, 9);
        Assert.Equal(2, commodity.PositionCount);
        Assert.Equal(new List<string> { "commodity", "stock" }, exposure.ByAssetType.Select(g => g.Key));

        // Ties on value (Tether 2,000 and xStocks 2,000) are broken by key.
        Assert.Equal(new List<string> { "paxos", "tether", "xstocks" }, exposure.ByIssuer.Select(g => g.Key));
        Assert.Equal("Paxos", exposure.ByIssuer[0].Name);
    }

    [Fact]
    public void Group_shares_sum_to_one()
    {
        var holdings = new[] { Hold(PaxgMint, 0.3), Hold(XautMint, 1.7), Hold(StockMint, 33) };

        WalletExposure exposure = WalletExposureService.Compute(holdings, Catalog);

        Assert.Equal(1.0, exposure.ByAssetType.Sum(g => g.Share!.Value), 9);
        Assert.Equal(1.0, exposure.ByIssuer.Sum(g => g.Share!.Value), 9);
        Assert.Equal(exposure.RwaValueUsd!.Value, exposure.ByIssuer.Sum(g => g.ValueUsd!.Value), 6);
        Assert.Equal(1.0, exposure.RwaShare!.Value, 9); // the wallet holds only RWAs
    }

    [Fact]
    public void Wallet_without_rwa_gives_an_empty_but_complete_exposure()
    {
        var holdings = new[] { Hold(UsdcMint, 50, valueUsd: 50), Hold(SolMint, 1, valueUsd: 150) };

        WalletExposure exposure = WalletExposureService.Compute(holdings, Catalog);

        Assert.False(exposure.HoldsRwa);
        Assert.Empty(exposure.Positions);
        Assert.Equal(0, exposure.RwaCount);
        Assert.Equal(0, exposure.IssuerCount);
        Assert.Equal(0, exposure.TokenCount);
        Assert.Equal(0, exposure.RwaValueUsd);
        Assert.Equal(200, exposure.WalletValueUsd);
        Assert.Equal(0, exposure.RwaShare);
        Assert.Empty(exposure.ByAssetType);
        Assert.Empty(exposure.ByIssuer);
        Assert.Equal(2, exposure.OtherTokens.Count);
    }

    [Fact]
    public void Empty_wallet_has_no_value_rather_than_zero()
    {
        WalletExposure exposure = WalletExposureService.Compute(Array.Empty<WalletHolding>(), Catalog);

        Assert.Equal(0, exposure.RwaValueUsd);
        Assert.Null(exposure.WalletValueUsd);
        Assert.Null(exposure.RwaShare);
        Assert.Equal(0, exposure.OtherTokens.Count);
        Assert.Null(exposure.OtherTokens.ValueUsd);
        Assert.Empty(exposure.OtherTokens.Top);
    }

    [Fact]
    public void Unknown_prices_fall_back_to_the_wallet_value_then_to_null()
    {
        WalletRwaToken[] catalog = new[] { Paxg(price: null), Xaut(price: null), Stock(price: double.NaN) };
        var holdings = new[]
        {
            Hold(PaxgMint, 2, valueUsd: 7_900), // wallet API value
            Hold(XautMint, 1, priceUsd: 3_950), // wallet API price × amount
            Hold(StockMint, 5), // nothing: unknown, never 0
            Hold(UsdcMint, 10), // other token without value
        };

        WalletExposure exposure = WalletExposureService.Compute(holdings, catalog);

        WalletRwaPosition paxg = exposure.Positions.Single(p => p.Mint == PaxgMint);
        Assert.Equal(7_900, paxg.ValueUsd);
        Assert.Equal(PositionValueSource.WalletApi, paxg.ValueSource);
        Assert.Null(paxg.PriceUsd);

        WalletRwaPosition xaut = exposure.Positions.Single(p => p.Mint == XautMint);
        Assert.Equal(3_950, xaut.ValueUsd);

        WalletRwaPosition stock = exposure.Positions.Single(p => p.Mint == StockMint);
        Assert.Null(stock.ValueUsd);
        Assert.Null(stock.PoolLiquidityShare);
        Assert.Equal(PositionValueSource.None, stock.ValueSource);
        Assert.Equal(StockMint, exposure.Positions[2].Mint); // unknown value sorts last

        Assert.Equal(11_850, exposure.RwaValueUsd);
        Assert.Equal(1, exposure.PositionsWithoutValue);
        Assert.Null(exposure.OtherTokens.ValueUsd);
        Assert.Equal(1, exposure.OtherTokens.WithoutValueCount);
        Assert.Equal(11_850, exposure.WalletValueUsd);

        WalletGroup stocks = exposure.ByAssetType.Single(g => g.Key == "stock");
        Assert.Null(stocks.ValueUsd);
        Assert.Null(stocks.Share);
        Assert.Equal("stock", exposure.ByAssetType[1].Key); // unknown value sorts last
    }

    [Fact]
    public void No_position_value_at_all_gives_null_totals()
    {
        WalletRwaToken[] catalog = new[] { Stock(price: null) };

        WalletExposure exposure = WalletExposureService.Compute(new[] { Hold(StockMint, 5) }, catalog);

        Assert.Null(exposure.RwaValueUsd);
        Assert.Null(exposure.WalletValueUsd);
        Assert.Null(exposure.RwaShare);
        Assert.Equal(1, exposure.PositionsWithoutValue);
    }

    [Fact]
    public void Position_is_compared_with_the_pool_liquidity()
    {
        WalletRwaToken[] catalog = new[] { Paxg(price: 4_000, liquidity: 150_000), Xaut(liquidity: 0), Stock(liquidity: null) };
        var holdings = new[] { Hold(PaxgMint, 7.5), Hold(XautMint, 1), Hold(StockMint, 1) };

        WalletExposure exposure = WalletExposureService.Compute(holdings, catalog);

        WalletRwaPosition paxg = exposure.Positions.Single(p => p.Mint == PaxgMint);
        Assert.Equal(30_000, paxg.ValueUsd);
        Assert.Equal(0.2, paxg.PoolLiquidityShare!.Value, 9);
        Assert.Equal(LiquidityClass.Thin, paxg.LiquidityClass);

        Assert.Null(exposure.Positions.Single(p => p.Mint == XautMint).PoolLiquidityShare); // liquidity 0
        Assert.Null(exposure.Positions.Single(p => p.Mint == StockMint).PoolLiquidityShare); // liquidity unknown
    }

    [Fact]
    public void Mints_are_matched_exactly_and_held_once()
    {
        var holdings = new[]
        {
            Hold(PaxgMint.ToLowerInvariant(), 1, valueUsd: 10), // differs by case: another token
            Hold(PaxgMint, 1),
            Hold(PaxgMint, 99), // duplicate: ignored
            Hold(XautMint, 0, valueUsd: 0), // zero balance: ignored
        };

        WalletExposure exposure = WalletExposureService.Compute(holdings, Catalog);

        WalletRwaPosition position = Assert.Single(exposure.Positions);
        Assert.Equal(PaxgMint, position.Mint);
        Assert.Equal(1, position.Amount);
        Assert.Equal(1, exposure.OtherTokens.Count);
    }

    [Fact]
    public void Other_tokens_list_is_capped_and_sorted()
    {
        var holdings = new List<WalletHolding>();
        for (int i = 1; i <= 60; i++)
        {
            holdings.Add(Hold("Other" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture), 1, valueUsd: i));
        }

        WalletExposure exposure = WalletExposureService.Compute(holdings, Catalog);

        Assert.Equal(60, exposure.OtherTokens.Count);
        Assert.Equal(1_830, exposure.OtherTokens.ValueUsd);
        Assert.Equal(0, exposure.OtherTokens.SmallCount);
        Assert.Equal(WalletExposureService.OtherTokensTopCount, exposure.OtherTokens.Top.Count);
        Assert.Equal("Other60", exposure.OtherTokens.Top[0].Mint);
    }

    [Fact]
    public void Other_tokens_below_one_dollar_or_without_value_are_counted_but_not_listed()
    {
        var holdings = new[]
        {
            Hold(SolMint, 10, valueUsd: 1_500),
            Hold(UsdcMint, 1, valueUsd: 1), // exactly the threshold: listed
            Hold("Dust1", 1_000, valueUsd: 0.99),
            Hold("Dust2", 5, valueUsd: 0),
            Hold("Spam", 1_000_000), // no value
        };

        WalletExposure exposure = WalletExposureService.Compute(holdings, Catalog);

        Assert.Equal(5, exposure.OtherTokens.Count);
        Assert.Equal(1_501.99, exposure.OtherTokens.ValueUsd!.Value, 9);
        Assert.Equal(1, exposure.OtherTokens.WithoutValueCount);
        Assert.Equal(3, exposure.OtherTokens.SmallCount);
        Assert.Equal(new[] { SolMint, UsdcMint }, exposure.OtherTokens.Top.Select(o => o.Mint));
    }

    [Fact]
    public void Negative_or_invalid_numbers_are_treated_as_missing()
    {
        WalletRwaToken[] catalog = new[] { Paxg(price: -1, liquidity: double.PositiveInfinity) };

        WalletExposure exposure = WalletExposureService.Compute(new[] { Hold(PaxgMint, 2, valueUsd: -5) }, catalog);

        WalletRwaPosition position = Assert.Single(exposure.Positions);
        Assert.Null(position.ValueUsd);
        Assert.Null(position.LiquidityUsd);
        Assert.Null(position.PoolLiquidityShare);
    }
}
