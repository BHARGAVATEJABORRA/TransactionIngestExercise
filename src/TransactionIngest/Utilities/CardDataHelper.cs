using System.Security.Cryptography;
using System.Text;

namespace TransactionIngest.Utilities;

public static class CardDataHelper
{
    public static string? GetLast4(string? cardNumber)
    {
        var normalized = Normalize(cardNumber);
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        return normalized.Length <= 4
            ? normalized
            : normalized[^4..];
    }

    public static string? ComputeHmacSha256(string? cardNumber, byte[] key)
    {
        var normalized = Normalize(cardNumber);
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        var bytes = Encoding.UTF8.GetBytes(normalized);
        var hash = HMACSHA256.HashData(key, bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string Normalize(string? cardNumber)
    {
        if (string.IsNullOrWhiteSpace(cardNumber))
        {
            return string.Empty;
        }

        var digits = cardNumber.Where(char.IsDigit).ToArray();
        return new string(digits);
    }
}
