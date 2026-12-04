using System.Numerics;

namespace RwaExplorer.Core.Wallet;

/// <summary>
/// Validation of Solana addresses (wallets and SPL mints): a public key of 32 bytes written in base58
/// (Bitcoin alphabet, without 0, O, I and l), 32 to 44 characters long.
/// Base58 is case-sensitive: an address is never upper- or lower-cased.
/// </summary>
public static class SolanaAddress
{
    public const int MinLength = 32;
    public const int MaxLength = 44;
    public const int PublicKeyLength = 32;

    private const string Alphabet = "123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz";

    /// <summary>The trimmed address, or null when <paramref name="value"/> is not a valid Solana address.</summary>
    public static string? Normalize(string? value)
    {
        if (value == null)
        {
            return null;
        }

        string trimmed = value.Trim();
        if (trimmed.Length < MinLength || trimmed.Length > MaxLength)
        {
            return null;
        }

        byte[]? bytes = DecodeBase58(trimmed);
        if (bytes == null || bytes.Length != PublicKeyLength)
        {
            return null;
        }

        return trimmed;
    }

    /// <summary>True when <paramref name="value"/>, once trimmed, is base58 and decodes to exactly 32 bytes.</summary>
    public static bool IsValid(string? value)
    {
        return Normalize(value) != null;
    }

    /// <summary>Decodes a base58 string (Bitcoin alphabet). Null when it contains a character outside the alphabet.</summary>
    public static byte[]? DecodeBase58(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        BigInteger number = BigInteger.Zero;
        foreach (char c in value)
        {
            int digit = Alphabet.IndexOf(c, StringComparison.Ordinal);
            if (digit < 0)
            {
                return null;
            }

            number = (number * 58) + digit;
        }

        // Each leading '1' encodes one leading zero byte.
        int leadingZeros = 0;
        while (leadingZeros < value.Length && value[leadingZeros] == '1')
        {
            leadingZeros++;
        }

        byte[] significant = Array.Empty<byte>();
        if (!number.IsZero)
        {
            significant = number.ToByteArray(isUnsigned: true, isBigEndian: true);
        }

        var result = new byte[leadingZeros + significant.Length];
        Array.Copy(significant, 0, result, leadingZeros, significant.Length);
        return result;
    }
}
