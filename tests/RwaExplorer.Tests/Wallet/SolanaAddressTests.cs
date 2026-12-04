using RwaExplorer.Core.Wallet;

namespace RwaExplorer.Tests.Wallet;

public class SolanaAddressTests
{
    /// <summary>Invented address, valid base58 of 32 bytes. Not a real wallet.</summary>
    public const string FakeWallet = "FakeWa11etAddress11111111111111111111111111";

    [Theory]
    [InlineData(FakeWallet)]
    [InlineData("11111111111111111111111111111111")] // system program: 32 zero bytes
    [InlineData("So11111111111111111111111111111111111111112")] // wrapped SOL mint
    [InlineData("5GgRAEmv8ZxF2PR5hY72Qs5x1bnQ6UK2RbTPoqJ3wSwW")] // PAX Gold mint (44 characters)
    [InlineData("  AymATz4TCL9sWNEEV9Kvyz45CHVhDZ6kUgjTJPzLpU9P  ")] // surrounding spaces are trimmed
    public void Valid_addresses(string address)
    {
        Assert.True(SolanaAddress.IsValid(address));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")] // too short
    [InlineData("5GgRAEmv8ZxF2PR5hY72Qs5x1bnQ6UK2RbTPoqJ3wSwWx")] // 45 characters
    [InlineData("0GgRAEmv8ZxF2PR5hY72Qs5x1bnQ6UK2RbTPoqJ3wSwW")] // '0' is not base58
    [InlineData("OGgRAEmv8ZxF2PR5hY72Qs5x1bnQ6UK2RbTPoqJ3wSwW")] // 'O'
    [InlineData("IGgRAEmv8ZxF2PR5hY72Qs5x1bnQ6UK2RbTPoqJ3wSwW")] // 'I'
    [InlineData("lGgRAEmv8ZxF2PR5hY72Qs5x1bnQ6UK2RbTPoqJ3wSwW")] // 'l'
    [InlineData("5GgRAEmv8ZxF2PR5hY72Qs5x1bnQ6UK2RbTPoqJ3w-wW")] // punctuation
    [InlineData("5GgRAEmv8ZxF2PR5hY72Qs5x1bnQ6UK2 bTPoqJ3wSwW")] // inner space
    [InlineData("0x52908400098527886E0F7030069857D2E4169EE7")] // Ethereum address
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")] // base58, but 33 bytes
    [InlineData("1111111111111111111111111111111111111111111")] // base58, but 43 zero bytes
    public void Invalid_addresses(string? address)
    {
        Assert.False(SolanaAddress.IsValid(address));
        Assert.Null(SolanaAddress.Normalize(address));
    }

    [Fact]
    public void Normalize_trims_and_keeps_the_case()
    {
        Assert.Equal(
            "AymATz4TCL9sWNEEV9Kvyz45CHVhDZ6kUgjTJPzLpU9P",
            SolanaAddress.Normalize(" AymATz4TCL9sWNEEV9Kvyz45CHVhDZ6kUgjTJPzLpU9P\n"));
    }

    [Fact]
    public void Base58_decoding_matches_known_values()
    {
        Assert.Equal(new byte[] { 0 }, SolanaAddress.DecodeBase58("1"));
        Assert.Equal(new byte[] { 57 }, SolanaAddress.DecodeBase58("z"));
        Assert.Equal(new byte[] { 58 }, SolanaAddress.DecodeBase58("21"));
        Assert.Equal(new byte[] { 0, 0, 1 }, SolanaAddress.DecodeBase58("112"));
        // "Hello World!" in the Bitcoin base58 alphabet.
        Assert.Equal("Hello World!"u8.ToArray(), SolanaAddress.DecodeBase58("2NEpo7TZRRrLZSi2U"));
        Assert.Empty(SolanaAddress.DecodeBase58("")!);
        Assert.Null(SolanaAddress.DecodeBase58("0"));

        byte[]? wrappedSol = SolanaAddress.DecodeBase58("So11111111111111111111111111111111111111112");
        Assert.NotNull(wrappedSol);
        Assert.Equal(32, wrappedSol.Length);
        Assert.Equal(0x06, wrappedSol[0]);
        Assert.Equal(0x01, wrappedSol[31]);
    }
}
