using System.Text.RegularExpressions;

namespace Bagevim.Api.Services;

/// <summary>
/// Validates and normalizes official Azerbaijani property ownership certificate (Kupça / Çıxarış) registry codes.
/// Standard format: KUP-AZ-XXXXXX or RX-YYYY-XXXXXX or numeric 7-12 digit registry number (e.g., KUP-AZ-104501).
/// </summary>
public static partial class AzerbaijaniKupcaValidator
{
    [GeneratedRegex(@"^(?:KUP-AZ-|RX-\d{4}-|ÇIX-|CIX-)?([A-Z0-9]{2,4}[-\s]?\d{4,10}|\d{6,12})$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex KupcaRegex();

    public static bool TryNormalize(string? rawCode, out string normalizedCode, out string? errorMessage)
    {
        normalizedCode = string.Empty;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(rawCode))
        {
            errorMessage = "Kupça (Çıxarış) reyestr kodu mütləq daxil edilməlidir (məs: KUP-AZ-104501).";
            return false;
        }

        var cleaned = rawCode.Trim().ToUpperInvariant().Replace(" ", "");

        if (cleaned.Length < 6 || !KupcaRegex().IsMatch(cleaned))
        {
            errorMessage = "Kupça (Çıxarış) kodu Azərbaycan Əmlak Reyestri formatına uyğun olmalıdır (məs: KUP-AZ-104501 və ya 7-10 rəqəmli reyestr nömrəsi).";
            return false;
        }

        // Standardize prefix if user entered only digits
        if (cleaned.All(char.IsDigit))
        {
            normalizedCode = $"KUP-AZ-{cleaned}";
        }
        else if (!cleaned.StartsWith("KUP-", StringComparison.OrdinalIgnoreCase) &&
                 !cleaned.StartsWith("RX-", StringComparison.OrdinalIgnoreCase))
        {
            normalizedCode = $"KUP-AZ-{cleaned.TrimStart('-')}";
        }
        else
        {
            normalizedCode = cleaned;
        }

        return true;
    }
}
