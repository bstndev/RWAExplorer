using RwaExplorer.Core.Analytics;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Depth;

namespace RwaExplorer.Tests.Analytics;

public class DepthAggregatorTests
{
    // Mints as stored by the catalog (original case); the tickers return them upper-cased.
    private const string NvdaxMint = "Xsc9qvGR1efVDFGLrVsmkzv3qi45LTBjeUKSPmx9qEh";
    private const string BackpackNvdaMint = "NVDAVuiB7hwd3m5Wa1JuHNovPaPG6BH1QNztbKFxNjv";
    private const string OndoNvdaMint = "gEGtLTPNQ7jcg25zTetkbmF7teoDLcrfTnQfmn2ondo";
    private const string PaxgMint = "5GgRAEmv8ZxF2PR5hY72Qs5x1bnQ6UK2RbTPoqJ3wSwW";
    private const string Usdc = "EPJFWDD5AUFQSSQEM2QN1XZYBAPC8G4WEGGKZWYTDT1V";

    private static DepthTicker Pool(
        string baseAddress, double? up, double? down, double? volume = 1_000, bool stale = false, bool anomaly = false, string dex = "Meteora")
    {
        return new DepthTicker(baseAddress, Usdc, dex, dex.ToLowerInvariant(), up, down, volume, stale, anomaly);
    }

    private static List<DepthTicker> FixtureTickers(string name)
    {
        RwaTickersDto page = Fixtures.Deserialize<RwaTickersDto>(name);
        return page.Tickers!.Select(DepthTickerMapping.ToDepthTicker).ToList();
    }

    [Fact]
    public void Matches_pools_to_mints_ignoring_case()
    {
        var tickers = new[] { Pool(NvdaxMint.ToUpperInvariant(), 100, 90) };

        TokenDepthResult result = Assert.Single(DepthAggregator.Aggregate(tickers, new[] { new DepthTokenInput(1, NvdaxMint) }));

        Assert.Equal(1, result.PoolCount);
        Assert.Equal(100, result.CostToMoveUp2PctUsd);
        Assert.Equal(90, result.CostToMoveDown2PctUsd);
    }

    [Fact]
    public void Cex_tickers_and_pools_of_other_tokens_are_ignored()
    {
        var tickers = new[]
        {
            new DepthTicker("NVDAX", "USDT", "Bybit", "bybit_spot", 500_000, 500_000, 9_000_000, false, false),
            Pool("0X45804880DE22913DAFE09F4980848ECE6ECBAF78", 1_000, 1_000),
            Pool(NvdaxMint.ToUpperInvariant(), 100, 100),
        };

        TokenDepthResult result = Assert.Single(DepthAggregator.Aggregate(tickers, new[] { new DepthTokenInput(1, NvdaxMint) }));

        Assert.Equal(1, result.PoolCount);
        Assert.Equal(100, result.CostToMoveUp2PctUsd);
    }

    [Fact]
    public void Depth_is_the_sum_over_the_pools_of_the_token()
    {
        var tickers = new[]
        {
            Pool(NvdaxMint, 100, 80, dex: "Raydium (CLMM)"),
            Pool(NvdaxMint, 50, 40, dex: "Orca"),
            Pool(NvdaxMint, 25, 20, dex: "Byreal"),
        };

        TokenDepthResult result = Assert.Single(DepthAggregator.Aggregate(tickers, new[] { new DepthTokenInput(1, NvdaxMint) }));

        Assert.Equal(175, result.CostToMoveUp2PctUsd);
        Assert.Equal(140, result.CostToMoveDown2PctUsd);
        Assert.Equal(3, result.CountedPoolCount);
    }

    [Fact]
    public void Stale_and_anomalous_pools_are_kept_in_the_detail_but_not_in_the_total()
    {
        var tickers = new[]
        {
            Pool(NvdaxMint, 100, 100, volume: 10),
            Pool(NvdaxMint, 5_000, 5_000, volume: 30, stale: true, dex: "Manifest"),
            Pool(NvdaxMint, 7_000, 7_000, volume: 20, anomaly: true),
        };

        TokenDepthResult result = Assert.Single(DepthAggregator.Aggregate(tickers, new[] { new DepthTokenInput(1, NvdaxMint) }));

        Assert.Equal(100, result.CostToMoveUp2PctUsd);
        Assert.Equal(3, result.PoolCount);
        Assert.Equal(1, result.CountedPoolCount);
        Assert.Equal(new List<double?> { 30, 20, 10 }, result.Pools.Select(p => p.VolumeUsd).ToList());
        Assert.False(result.Pools[0].Counted);
        Assert.True(result.Pools[2].Counted);
    }

    [Fact]
    public void A_zero_cost_is_unknown_not_zero()
    {
        var tickers = new[] { Pool(NvdaxMint, 0, 0), Pool(BackpackNvdaMint, 0, 0), Pool(BackpackNvdaMint, 40, double.NaN) };
        var tokens = new[] { new DepthTokenInput(1, NvdaxMint), new DepthTokenInput(2, BackpackNvdaMint) };

        IReadOnlyList<TokenDepthResult> results = DepthAggregator.Aggregate(tickers, tokens);

        Assert.Null(results[0].CostToMoveUp2PctUsd);
        Assert.Null(results[0].CostToMoveDown2PctUsd);
        Assert.Null(results[0].Pools[0].CostToMoveUp2PctUsd);
        Assert.Equal(1, results[0].PoolCount);
        Assert.Equal(40, results[1].CostToMoveUp2PctUsd);  // the zero pool adds nothing
        Assert.Null(results[1].CostToMoveDown2PctUsd);     // 0 and NaN: nothing known
    }

    [Fact]
    public void A_token_without_any_usable_pool_has_no_depth()
    {
        var tickers = new[] { Pool(NvdaxMint, 100, 100, stale: true) };
        var tokens = new[] { new DepthTokenInput(1, NvdaxMint), new DepthTokenInput(2, OndoNvdaMint) };

        IReadOnlyList<TokenDepthResult> results = DepthAggregator.Aggregate(tickers, tokens);

        Assert.Equal(new List<int> { 1, 2 }, results.Select(r => r.TokenId).ToList());
        Assert.Null(results[0].CostToMoveUp2PctUsd);
        Assert.Equal(1, results[0].PoolCount);
        Assert.Null(results[1].CostToMoveUp2PctUsd);
        Assert.Null(results[1].CostToMoveDown2PctUsd);
        Assert.Equal(0, results[1].PoolCount);
        Assert.Empty(results[1].Pools);
    }

    [Fact]
    public void Mints_equal_but_for_case_are_ambiguous_and_skipped()
    {
        string upper = NvdaxMint.ToUpperInvariant();
        var tokens = new[] { new DepthTokenInput(1, NvdaxMint), new DepthTokenInput(2, upper) };

        IReadOnlyList<TokenDepthResult> results = DepthAggregator.Aggregate(new[] { Pool(upper, 100, 100) }, tokens);

        Assert.All(results, r => Assert.Equal(0, r.PoolCount));
    }

    [Fact]
    public void Real_nvidia_page_gives_the_depth_of_each_solana_version()
    {
        var tokens = new[]
        {
            new DepthTokenInput(1, NvdaxMint),
            new DepthTokenInput(2, BackpackNvdaMint),
            new DepthTokenInput(3, OndoNvdaMint),
        };

        IReadOnlyList<TokenDepthResult> results = DepthAggregator.Aggregate(FixtureTickers("rwas-nvidia-tickers.json"), tokens);

        // xStocks: 13 pools on page 1, one of them a stale Manifest pool with a cost of 0.
        TokenDepthResult nvdax = results[0];
        Assert.Equal(13, nvdax.PoolCount);
        Assert.Equal(12, nvdax.CountedPoolCount);
        Assert.Equal(78_582.41, nvdax.CostToMoveUp2PctUsd!.Value, 2);
        Assert.Equal(78_346.30, nvdax.CostToMoveDown2PctUsd!.Value, 2);
        Assert.Equal("Raydium (CLMM)", nvdax.Pools[0].MarketName);
        Assert.Equal(Usdc, nvdax.Pools[0].QuoteAddress);
        PoolDepth manifest = Assert.Single(nvdax.Pools, p => p.MarketId == "manifest");
        Assert.True(manifest.IsStale);
        Assert.Null(manifest.CostToMoveUp2PctUsd);

        // Backpack: 11 pools, one stale and anomalous.
        TokenDepthResult backpack = results[1];
        Assert.Equal(11, backpack.PoolCount);
        Assert.Equal(10, backpack.CountedPoolCount);
        Assert.Equal(41_653.22, backpack.CostToMoveUp2PctUsd!.Value, 2);

        // Ondo: no Solana pool on this page.
        Assert.Equal(0, results[2].PoolCount);
        Assert.Null(results[2].CostToMoveUp2PctUsd);
    }

    [Fact]
    public void Real_gold_page_has_only_cex_and_other_chains()
    {
        // 100 tickers (CEX, Ethereum, BSC), none of them on Solana: the Solana versions of gold get no depth.
        TokenDepthResult paxg = Assert.Single(
            DepthAggregator.Aggregate(FixtureTickers("rwas-gold-tickers.json"), new[] { new DepthTokenInput(7, PaxgMint) }));

        Assert.Equal(0, paxg.PoolCount);
        Assert.Null(paxg.CostToMoveUp2PctUsd);
        Assert.Null(paxg.CostToMoveDown2PctUsd);
    }
}
