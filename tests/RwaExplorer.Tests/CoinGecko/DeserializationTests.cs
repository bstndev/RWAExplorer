using RwaExplorer.Infrastructure.CoinGecko;

namespace RwaExplorer.Tests.CoinGecko;

/// <summary>DTOs must read the real payloads captured during the POC.</summary>
public class DeserializationTests
{
    [Fact]
    public void Issuers_list_is_read()
    {
        List<RwaIssuerDto> issuers = Fixtures.Deserialize<List<RwaIssuerDto>>("rwas-issuers-list.json");

        Assert.NotEmpty(issuers);
        Assert.Contains(issuers, i => i.Id == "xstocks-ecosystem" && i.Name == "xStocks");
        Assert.Contains(issuers, i => i.Id == "ondo-tokenized-assets");
    }

    [Fact]
    public void Rwa_list_reads_asset_type()
    {
        List<RwaListItemDto> list = Fixtures.Deserialize<List<RwaListItemDto>>("rwas-list.json");

        Assert.Equal(30, list.Count);
        Assert.All(list, r => Assert.False(string.IsNullOrEmpty(r.Id)));
        Assert.Contains(list, r => r.AssetType == "stock");
    }

    [Fact]
    public void Rwa_markets_reads_aggregated_tokenized_market_data()
    {
        List<RwaMarketDto> markets = Fixtures.Deserialize<List<RwaMarketDto>>("rwas-markets.json");

        RwaMarketDto gold = Assert.Single(markets, m => m.Id == "gold");
        Assert.Equal("commodity", gold.AssetType);
        Assert.NotNull(gold.TokenizedMarketData);
        Assert.True(gold.TokenizedMarketData.CurrentPrice > 0);
        Assert.True(gold.TokenizedMarketData.MarketCap > 0);
        Assert.NotNull(gold.TokenizedMarketData.LastUpdated);
    }

    [Fact]
    public void Rwa_detail_exposes_tokens_platforms_and_issuers()
    {
        RwaDetailDto nvidia = Fixtures.Deserialize<RwaDetailDto>("rwas-nvidia-tokens.json");

        Assert.Equal("nvidia", nvidia.Id);
        Assert.NotNull(nvidia.Tokens);
        RwaTokenDto xstock = Assert.Single(nvidia.Tokens, t => t.Id == "nvidia-xstock");
        Assert.Equal("xstocks-ecosystem", xstock.IssuerDetails?.Id);
        Assert.NotNull(xstock.Platforms);
        Assert.Equal("Xsc9qvGR1efVDFGLrVsmkzv3qi45LTBjeUKSPmx9qEh", xstock.Platforms["solana"]);
        Assert.True(xstock.Platforms.Count > 1); // multi-chain token
    }

    [Fact]
    public void Rwa_detail_lists_several_solana_issuers_for_gold()
    {
        RwaDetailDto gold = Fixtures.Deserialize<RwaDetailDto>("rwas-gold-tokens.json");

        List<string?> solanaIssuers = gold.Tokens!
            .Where(t => t.Platforms?.ContainsKey("solana") == true)
            .Select(t => t.IssuerDetails?.Id)
            .Distinct()
            .ToList();

        Assert.True(solanaIssuers.Count >= 2, $"expected several Solana issuers, got {solanaIssuers.Count}");
    }

    [Fact]
    public void Onchain_tokens_parse_numbers_sent_as_strings()
    {
        OnchainEnvelope<OnchainTokenDto> envelope = Fixtures.Deserialize<OnchainEnvelope<OnchainTokenDto>>("onchain-solana-tokens-multi.json");

        Assert.NotNull(envelope.Data);
        OnchainTokenDto paxg = Assert.Single(envelope.Data, d => d.Attributes?.Symbol == "PAXG").Attributes!;
        Assert.Equal("5GgRAEmv8ZxF2PR5hY72Qs5x1bnQ6UK2RbTPoqJ3wSwW", paxg.Address);
        Assert.Equal("pax-gold", paxg.CoingeckoCoinId);
        Assert.Equal(4924.640696, paxg.NormalizedTotalSupply!.Value, 6);
        Assert.True(paxg.PriceUsd > 1000);
        Assert.True(paxg.TotalReserveInUsd > 0);
        Assert.True(paxg.VolumeUsd?.H24 > 0);
        // Pitfall found in the POC: onchain market_cap_usd is the coin's GLOBAL market cap, far above the Solana value.
        Assert.True(paxg.MarketCapUsd > paxg.FdvUsd * 10);
    }

    [Fact]
    public void Coin_markets_read_reference_price_and_market_cap()
    {
        List<CoinMarketDto> coins = Fixtures.Deserialize<List<CoinMarketDto>>("coins-markets.json");

        CoinMarketDto paxg = Assert.Single(coins, c => c.Id == "pax-gold");
        Assert.True(paxg.CurrentPrice > 1000);
        Assert.True(paxg.MarketCap > 0);
        Assert.True(paxg.CirculatingSupply > 0);
    }

    [Fact]
    public void Coin_markets_read_the_24h_price_change()
    {
        // The snake_case policy alone maps this property to "price_change_percentage24h" (no underscore before
        // the digits), which CoinGecko does not send: the name must be explicit.
        List<CoinMarketDto> coins = Fixtures.Deserialize<List<CoinMarketDto>>("coins-markets.json");

        CoinMarketDto paxg = Assert.Single(coins, c => c.Id == "pax-gold");
        Assert.NotNull(paxg.PriceChangePercentage24h);
        Assert.True(coins.Count(c => c.PriceChangePercentage24h != null) > coins.Count / 2);
    }

    [Fact]
    public void Rwa_markets_read_the_24h_price_change()
    {
        List<RwaMarketDto> markets = Fixtures.Deserialize<List<RwaMarketDto>>("rwas-markets.json");

        Assert.Contains(markets, m => m.TokenizedMarketData?.PriceChangePercentage24h != null);
    }

    [Fact]
    public void Issuer_detail_lists_tokens_with_platforms_but_no_rwa()
    {
        RwaIssuerDetailDto paxos = Fixtures.Deserialize<RwaIssuerDetailDto>("rwas-issuer-paxos.json");

        Assert.Equal("paxos-ecosystem", paxos.Id);
        Assert.NotNull(paxos.Image?.Small);
        RwaIssuerTokenDto paxg = Assert.Single(paxos.Tokens!);
        Assert.Equal("pax-gold", paxg.Id);
        Assert.Equal("5GgRAEmv8ZxF2PR5hY72Qs5x1bnQ6UK2RbTPoqJ3wSwW", paxg.Platforms!["solana"]);
    }
}
