using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RwaExplorer.Core.Domain;
using RwaExplorer.Tests.Wallet;
using RwaExplorer.Web.Controllers;
using RwaExplorer.Web.Formatting;
using RwaExplorer.Web.Models;

namespace RwaExplorer.Tests.Web;

public class WalletPageTests
{
    private const string Wallet = SolanaAddressTests.FakeWallet;

    /// <summary>A token mint: a public address, used here only as a second valid address.</summary>
    private const string OtherAddress = "So11111111111111111111111111111111111111112";

    private static WalletOptions Bind(string json)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(json)))
            .Build();

        IServiceProvider services = new ServiceCollection()
            .Configure<WalletOptions>(configuration.GetSection(WalletOptions.SectionName))
            .BuildServiceProvider();
        return services.GetRequiredService<IOptions<WalletOptions>>().Value;
    }

    [Fact]
    public void Empty_sample_list_hides_the_sample_button()
    {
        WalletOptions options = Bind("""{ "Wallet": { "SampleAddresses": [] } }""");

        WalletPageModel model = WalletPageModel.Create(options);

        Assert.Empty(model.SampleAddresses);
        Assert.False(model.HasSamples);
    }

    [Fact]
    public void Missing_section_means_no_sample()
    {
        WalletOptions options = Bind("""{ "Other": {} }""");

        Assert.False(WalletPageModel.Create(options).HasSamples);
    }

    [Fact]
    public void Sample_addresses_are_bound_from_configuration_in_order()
    {
        WalletOptions options = Bind($$"""{ "Wallet": { "SampleAddresses": [ "{{Wallet}}", "{{OtherAddress}}" ] } }""");

        WalletPageModel model = WalletPageModel.Create(options);

        Assert.True(model.HasSamples);
        Assert.Equal(new[] { Wallet, OtherAddress }, model.SampleAddresses);
    }

    [Fact]
    public void Invalid_and_duplicate_samples_are_dropped_and_spaces_trimmed()
    {
        var options = new WalletOptions();
        options.SampleAddresses.Add("  " + Wallet + " ");
        options.SampleAddresses.Add("not-an-address");
        options.SampleAddresses.Add("");
        options.SampleAddresses.Add(Wallet);
        options.SampleAddresses.Add("0o11111111111111111111111111111111111111112"); // "0" is not base58

        WalletPageModel model = WalletPageModel.Create(options);

        Assert.Equal(new[] { Wallet }, model.SampleAddresses);
    }

    [Fact]
    public void Every_liquidity_class_is_handed_to_the_page_script_with_the_site_texts()
    {
        WalletPageModel model = WalletPageModel.Create(new WalletOptions());

        LiquidityClass[] all = Enum.GetValues<LiquidityClass>();
        Assert.Equal(all.Length, model.LiquidityClasses.Count);
        foreach (LiquidityClass liquidityClass in all)
        {
            LiquidityClassText text = Assert.Single(model.LiquidityClasses, c => c.Name == liquidityClass.ToString());
            Assert.Equal(LiquidityText.Label(liquidityClass), text.Label);
            Assert.Equal(LiquidityText.CssClass(liquidityClass), text.CssClass);
            Assert.Equal(LiquidityText.Definition(liquidityClass), text.Definition);
        }
    }

    [Fact]
    public void Page_renders_the_configured_samples()
    {
        var options = new WalletOptions();
        options.SampleAddresses.Add(Wallet);
        var controller = new WalletController(Options.Create(options));

        IActionResult result = controller.Index();

        ViewResult view = Assert.IsType<ViewResult>(result);
        WalletPageModel model = Assert.IsType<WalletPageModel>(view.Model);
        Assert.Equal(new[] { Wallet }, model.SampleAddresses);
    }
}
