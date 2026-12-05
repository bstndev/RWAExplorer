using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Analytics.Insights;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Tests.Analytics.Insights;
using RwaExplorer.Tests.Sync;
using RwaExplorer.Web.Controllers;
using RwaExplorer.Web.Models;
using RwaExplorer.Web.Og;
using RwaExplorer.Web.Pulse;
using SkiaSharp;

namespace RwaExplorer.Tests.Web;

internal static class PulseTestData
{
    public static readonly DateOnly Day = new DateOnly(2026, 12, 4);

    /// <summary>A read where the market grew from $1M to $1.2M over the week, with the insights the rules find.</summary>
    public static PulseDay Read(bool withWeekAgo = true)
    {
        MarketState now = InsightTestData.Current(
            InsightTestData.Token(1, value: 1_200_000, liquidity: 60_000, change24h: 4.2),
            InsightTestData.Token(2, rwa: "tesla", value: 2_000_000, liquidity: 500, cls: LiquidityClass.Illiquid));
        MarketState? weekAgo = null;
        if (withWeekAgo)
        {
            weekAgo = InsightTestData.Previous(
                InsightTestData.Token(1, value: 1_000_000, liquidity: 50_000),
                InsightTestData.Token(2, rwa: "tesla", value: 1_000_000, liquidity: 500, cls: LiquidityClass.Illiquid));
        }

        IReadOnlyList<Insight> insights = InsightEngine.CreateDefault(InsightOptions.Default).Run(now, weekAgo);
        return new PulseDay(Day, now, weekAgo, insights);
    }
}

public class PulseLinksTests
{
    [Fact]
    public void Links_name_the_day()
    {
        DateOnly day = new DateOnly(2026, 12, 5);

        Assert.Equal("/?d=2026-12-05", PulseLinks.SharePath(day));
        Assert.Equal("/og/2026-12-05.png", PulseLinks.ImagePath(day));
        Assert.Equal("solana-rwa-pulse-2026-12-05.png", PulseLinks.ImageFileName(day));
        Assert.Equal("5 Dec 2026", PulseLinks.DisplayDate(day));
    }

    [Theory]
    [InlineData("2026-12-05", true)]
    [InlineData(" 2026-12-05 ", true)]
    [InlineData("2026-13-01", false)]
    [InlineData("05/12/2026", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_iso_days_are_read(string? value, bool expected)
    {
        DateOnly day;
        Assert.Equal(expected, PulseLinks.TryParseDay(value, out day));
    }

    [Fact]
    public void X_intent_escapes_text_and_link()
    {
        string url = PulseLinks.XIntentUrl("Value +3% & more", "https://example.org/?d=2026-12-05");

        Assert.Equal(
            "https://x.com/intent/post?text=Value%20%2B3%25%20%26%20more&url=https%3A%2F%2Fexample.org%2F%3Fd%3D2026-12-05",
            url);
    }

    [Fact]
    public void Share_text_starts_with_the_title_and_stays_short()
    {
        PulseDay read = PulseTestData.Read();
        string text = PulseLinks.ShareText(read);

        Assert.StartsWith("Solana RWA Pulse, 4 Dec 2026. ", text, StringComparison.Ordinal);
        Assert.True(text.Length <= PulseLinks.MaxShareTextLength);
    }

    [Fact]
    public void Share_text_of_a_quiet_day_still_reads_well()
    {
        PulseDay read = PulseTestData.Read() with { Insights = Array.Empty<Insight>() };

        Assert.Equal("Solana RWA Pulse, 4 Dec 2026: the Solana RWA market in one card.", PulseLinks.ShareText(read));
    }
}

public class PulseDayTests
{
    [Fact]
    public void Value_change_compares_with_the_week_ago_total()
    {
        PulseDay read = PulseTestData.Read();

        Assert.Equal(3_200_000, read.ValueUsd);
        Assert.Equal(60, read.ValueChangePct!.Value, 6);
    }

    [Fact]
    public void Value_change_is_unknown_without_a_week_ago_state()
    {
        Assert.Null(PulseTestData.Read(withWeekAgo: false).ValueChangePct);
    }

    [Fact]
    public void Dashboard_caption_says_what_is_compared()
    {
        HomeIndexModel full = HomeModelTestData.Model(Array.Empty<TokenStateRow>(), PulseTestData.Read());
        HomeIndexModel firstWeek = HomeModelTestData.Model(Array.Empty<TokenStateRow>(), PulseTestData.Read(withWeekAgo: false));
        HomeIndexModel none = HomeModelTestData.Model(Array.Empty<TokenStateRow>());

        Assert.StartsWith("Market at 00:00 UTC on 4 Dec 2026, compared with 7 days earlier.", full.PulseCaption, StringComparison.Ordinal);
        Assert.Contains("No data from 7 days earlier yet", firstWeek.PulseCaption, StringComparison.Ordinal);
        Assert.Equal("", none.PulseCaption);
    }

    [Fact]
    public void Dashboard_carries_the_matrix_key_facts()
    {
        HomeIndexModel model = HomeModelTestData.Model(new[]
        {
            InsightTestData.Token(1, rwa: "nvidia") with { IssuerId = "xstocks" },
            InsightTestData.Token(2, rwa: "nvidia") with { IssuerId = "ondo" },
        });

        Assert.StartsWith("1 of 1 RWA", model.MarketFacts[0].Text, StringComparison.Ordinal);
        Assert.StartsWith("/matrix", model.MarketFacts[0].Href, StringComparison.Ordinal);
    }
}

public class OgCardRendererTests
{
    [Fact]
    public void Card_is_a_1200_by_630_png()
    {
        byte[] png = OgCardRenderer.Render(PulseTestData.Read());

        using SKBitmap? bitmap = SKBitmap.Decode(png);
        Assert.NotNull(bitmap);
        Assert.Equal(1200, bitmap.Width);
        Assert.Equal(630, bitmap.Height);
    }

    [Fact]
    public void Same_read_gives_the_same_bytes()
    {
        Assert.Equal(OgCardRenderer.Render(PulseTestData.Read()), OgCardRenderer.Render(PulseTestData.Read()));
    }

    [Fact]
    public void A_quiet_day_and_a_first_week_still_render()
    {
        PulseDay quiet = PulseTestData.Read(withWeekAgo: false) with { Insights = Array.Empty<Insight>() };

        Assert.NotEmpty(OgCardRenderer.Render(quiet));
    }

    [Fact]
    public void Long_text_is_cut_to_the_line_limit_with_an_ellipsis()
    {
        using var font = new SKFont(SKTypeface.Default, 26);
        string text = string.Join(" ", Enumerable.Repeat("liquidity", 60));

        IReadOnlyList<string> lines = OgCardRenderer.Wrap(text, font, 400, 2);

        Assert.Equal(2, lines.Count);
        Assert.EndsWith("…", lines[1], StringComparison.Ordinal);
        Assert.All(lines, l => Assert.True(font.MeasureText(l) <= 400));
    }

    [Fact]
    public void Short_text_keeps_one_line()
    {
        using var font = new SKFont(SKTypeface.Default, 26);

        Assert.Equal("Short fact.", Assert.Single(OgCardRenderer.Wrap("Short fact.", font, 400, 2)));
    }
}

/// <summary>The daily read and its image come from the stored snapshots (real SQL on SQLite).</summary>
public class PulseServiceTests : IAsyncLifetime
{
    private static readonly DateOnly Day = new DateOnly(2026, 12, 4);
    private static readonly DateTime Midnight = new DateTime(2026, 12, 4, 0, 0, 0, DateTimeKind.Utc);

    private TestDatabase _database = null!;
    private string _ogFolder = "";

    public async Task InitializeAsync()
    {
        _ogFolder = Path.Combine(Path.GetTempPath(), "rwaexplorer-og-tests-" + Guid.NewGuid().ToString("N"));
        _database = await TestDatabase.CreateAsync();
        await using AppDbContext db = _database.NewContext();

        db.Issuers.Add(new Issuer { Id = "xstocks", Name = "xStocks", UpdatedAtUtc = Midnight });
        db.Rwas.Add(new Rwa { Id = "nvidia", Name = "NVIDIA", Symbol = "nvda", AssetType = "stock", UpdatedAtUtc = Midnight });
        var token = new Token
        {
            RwaId = "nvidia", IssuerId = "xstocks", Chain = Chains.Solana, Address = "MintA", Symbol = "NVDAx",
            FirstSeenAtUtc = Midnight.AddDays(-30), LastSeenAtUtc = Midnight,
        };
        db.Tokens.Add(token);
        await db.SaveChangesAsync();

        db.TokenSnapshots.AddRange(
            Snapshot(token.Id, Midnight.AddDays(-7).AddHours(-1), 1_000_000),
            Snapshot(token.Id, Midnight.AddHours(-1), 1_300_000),
            Snapshot(token.Id, Midnight.AddHours(5), 9_999_999));
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _database.DisposeAsync();
        if (Directory.Exists(_ogFolder))
        {
            Directory.Delete(_ogFolder, true);
        }
    }

    private static TokenSnapshot Snapshot(int tokenId, DateTime at, double value)
    {
        return new TokenSnapshot
        {
            TokenId = tokenId,
            AtUtc = at,
            SolanaValueUsd = value,
            ValueStatus = ValueStatus.Ok,
            LiquidityUsd = value / 10,
            LiquidityClass = LiquidityClass.Tradable,
        };
    }

    private PulseService NewService(AppDbContext db)
    {
        return new PulseService(new MarketStateReader(db), new MemoryCache(new MemoryCacheOptions()));
    }

    [Fact]
    public async Task Read_takes_the_market_at_midnight_and_a_week_before()
    {
        await using AppDbContext db = _database.NewContext();

        PulseDay? read = await NewService(db).ForDayAsync(Day);

        Assert.NotNull(read);
        Assert.Equal(1_300_000, read.ValueUsd);
        Assert.Equal(30, read.ValueChangePct!.Value, 6);
        Assert.Contains(read.Insights, i => i.RuleId == InsightRuleIds.MarketTotals);
    }

    [Fact]
    public async Task A_day_without_snapshots_has_no_read()
    {
        await using AppDbContext db = _database.NewContext();

        Assert.Null(await NewService(db).ForDayAsync(Day.AddDays(-20)));
    }

    [Fact]
    public async Task Latest_read_is_that_of_the_latest_snapshot_day()
    {
        await using AppDbContext db = _database.NewContext();

        PulseDay? read = await NewService(db).LatestAsync(Midnight.AddHours(5));

        Assert.NotNull(read);
        Assert.Equal(Day, read.Day);
    }

    [Fact]
    public async Task Latest_read_steps_back_to_the_last_day_with_data_after_a_sync_gap()
    {
        await using AppDbContext db = _database.NewContext();

        // Next sync two days later: at the two midnights in between, the last snapshot (4 Dec 05:00) is too old.
        PulseDay? read = await NewService(db).LatestAsync(Midnight.AddDays(2).AddHours(10));

        Assert.NotNull(read);
        Assert.Equal(Day, read.Day);
    }

    [Fact]
    public async Task Latest_read_is_null_when_no_recent_day_has_data()
    {
        await using AppDbContext db = _database.NewContext();

        Assert.Null(await NewService(db).LatestAsync(Midnight.AddDays(PulseService.MaxDaysBack + 3)));
    }

    [Fact]
    public void Latest_day_is_the_day_of_the_latest_snapshot()
    {
        Assert.Equal(Day, PulseService.LatestDay(Midnight.AddHours(23)));
    }

    private OgController NewController(AppDbContext db, DateTime nowUtc)
    {
        var controller = new OgController(
            NewService(db),
            new OgImageStore(_ogFolder),
            new ManualTimeProvider(new DateTimeOffset(nowUtc)));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        return controller;
    }

    [Theory]
    [InlineData("not-a-day")]
    [InlineData("2026-12-05")]
    [InlineData("2026-11-01")]
    public async Task Image_is_not_found_for_a_bad_future_or_empty_day(string day)
    {
        await using AppDbContext db = _database.NewContext();

        IActionResult result = await NewController(db, Midnight.AddHours(12)).Card(day, CancellationToken.None);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task Settled_day_image_is_served_and_cached_on_disk()
    {
        await using AppDbContext db = _database.NewContext();
        OgController controller = NewController(db, Midnight.AddHours(12));

        IActionResult result = await controller.Card("2026-12-04", CancellationToken.None);

        FileContentResult file = Assert.IsType<FileContentResult>(result);
        Assert.Equal("image/png", file.ContentType);
        Assert.True(File.Exists(new OgImageStore(_ogFolder).PathFor(Day)));
        Assert.Equal("public, max-age=86400", controller.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task Image_of_a_day_not_yet_settled_is_not_cached_on_disk()
    {
        await using AppDbContext db = _database.NewContext();
        OgController controller = NewController(db, Midnight.AddMinutes(10));

        IActionResult result = await controller.Card("2026-12-04", CancellationToken.None);

        Assert.IsType<FileContentResult>(result);
        Assert.False(File.Exists(new OgImageStore(_ogFolder).PathFor(Day)));
        Assert.Equal("public, max-age=600", controller.Response.Headers.CacheControl.ToString());
    }
}
