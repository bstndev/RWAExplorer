using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Web.Formatting;
using RwaExplorer.Web.Models;
using RwaExplorer.Web.Navigation;

namespace RwaExplorer.Tests.Web;

public class CatalogFormatTests
{
    [Theory]
    [InlineData(181.234, "$181.23")]
    [InlineData(4215.8, "$4,215.80")]
    [InlineData(0.42101, "$0.4210")]
    [InlineData(0.000012, "$0.000012")]
    [InlineData(0.0, "$0")]
    public void Prices_are_precise_and_never_abbreviated(double price, string expected)
    {
        Assert.Equal(expected, CatalogFormat.Price(price));
    }

    [Fact]
    public void Missing_numbers_are_not_available()
    {
        Assert.Equal("n/a", CatalogFormat.Price(null));
        Assert.Equal("n/a", CatalogFormat.Price(double.NaN));
        Assert.Equal("n/a", CatalogFormat.Deviation(null));
    }

    [Fact]
    public void Deviation_is_a_signed_percentage()
    {
        Assert.Equal("+1.2%", CatalogFormat.Deviation(0.012));
        Assert.Equal("-0.4%", CatalogFormat.Deviation(-0.004));
        Assert.Equal("is-pos", CatalogFormat.DeltaClass(0.5));
        Assert.Equal("is-neg", CatalogFormat.DeltaClass(-0.5));
        Assert.Equal("", CatalogFormat.DeltaClass(null));
    }

    [Theory]
    [InlineData(0.04)]
    [InlineData(-0.04)]
    [InlineData(0.0)]
    public void A_change_shown_as_zero_is_not_coloured(double percent)
    {
        Assert.Equal("0.0%", DisplayFormat.Change(percent));
        Assert.Equal("", CatalogFormat.DeltaClass(percent));
    }

    [Fact]
    public void A_group_without_any_value_or_pool_is_unknown_not_zero()
    {
        MarketAggregate none = new MarketAggregate("stock", 3, 1, 1, 0, 0, 0, 3, 0, 0, 0, 3);
        Assert.Null(CatalogFormat.VerifiedValue(none));
        Assert.Null(CatalogFormat.KnownLiquidity(none));

        MarketAggregate some = new MarketAggregate("stock", 3, 1, 1, 1200, 50, 50, 2, 0, 1, 0, 2);
        Assert.Equal(1200, CatalogFormat.VerifiedValue(some));
        Assert.Equal(50, CatalogFormat.KnownLiquidity(some));
    }

    [Fact]
    public void Addresses_are_shortened_and_known_quotes_named()
    {
        Assert.Equal("Xsc9qv…x9qEh", CatalogFormat.ShortAddress("Xsc9qvGR1efVDFGLrVsmkzv3qi45LTBjeUKSPmx9qEh"));
        Assert.Equal("USDC", CatalogFormat.QuoteAsset("EPJFWDD5AUFQSSQEM2QN1XZYBAPC8G4WEGGKZWYTDT1V"));
        Assert.Equal("SOL", CatalogFormat.QuoteAsset("So11111111111111111111111111111111111111112"));
    }

    [Fact]
    public void Links_escape_ids()
    {
        Assert.Equal("/rwa/s%26p-500", Links.Rwa("s&p-500"));
        Assert.Equal("/matrix#rwa-gold", Links.MatrixRow("gold"));
        Assert.Equal("/tokens?issuer=a%20b", Links.Tokens("issuer", "a b"));
        Assert.Equal("https://www.coingecko.com/en/coins/nvidia-xstock", Links.CoinGecko("nvidia-xstock", "Mint"));
        Assert.Equal("https://www.geckoterminal.com/solana/tokens/Mint", Links.CoinGecko(null, "Mint"));
        Assert.Equal("https://jup.ag/swap?buy=Mint&sell=So11111111111111111111111111111111111111112", Links.Jupiter("Mint"));
    }

    [Fact]
    public void Trade_link_is_hidden_when_no_pool_is_known()
    {
        Assert.True(LiquidityText.ShowTradeLink(LiquidityClass.Tradable));
        Assert.True(LiquidityText.ShowTradeLink(LiquidityClass.Thin));
        Assert.True(LiquidityText.ShowTradeLink(LiquidityClass.Illiquid));
        Assert.False(LiquidityText.ShowTradeLink(LiquidityClass.NoData));
    }

    [Fact]
    public void Badge_tooltip_gives_the_reason_of_the_class()
    {
        var row = new TokenStateRow
        {
            TokenId = 1, Mint = "M", RwaId = "r", RwaName = "R", RwaSymbol = "r",
            LiquidityUsd = 100_000, Volume24hUsd = 10_000, SolanaValueUsd = 1_000_000, ValueStatus = ValueStatus.Ok,
            LiquidityClass = LiquidityClass.Tradable,
        };

        LiquidityBadgeModel badge = CatalogPresenter.Badge(row);

        Assert.Equal(LiquidityReason.Tradable, badge.Reason);
        Assert.Null(CatalogPresenter.Badge(row with { LiquidityClass = LiquidityClass.Thin }).Reason);
    }
}

public class PoolPriceTests
{
    [Fact]
    public void Pool_price_is_shown_only_when_the_token_is_the_base_side()
    {
        var asBase = new RwaExplorer.Infrastructure.Pools.TokenPool("P1", "NVDAx / USDC", 144.1, 1, 1, null);
        var asQuote = new RwaExplorer.Infrastructure.Pools.TokenPool("P2", "SI / NVDAx", 0.0176, 1, 1, null);
        var unnamed = new RwaExplorer.Infrastructure.Pools.TokenPool("P3", null, 1, 1, 1, null);

        Assert.Equal(144.1, CatalogPresenter.PoolPrice(asBase, "nvdax"));
        Assert.Null(CatalogPresenter.PoolPrice(asQuote, "nvdax"));
        Assert.Null(CatalogPresenter.PoolPrice(unnamed, "nvdax"));
        Assert.Null(CatalogPresenter.PoolPrice(asBase, null));
    }
}
