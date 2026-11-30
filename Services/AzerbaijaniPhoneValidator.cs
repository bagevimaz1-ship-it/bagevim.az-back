using System.Text.RegularExpressions;

namespace Bagevim.Api.Services;

public static partial class AzerbaijaniPhoneValidator
{
    // Strict Azerbaijani mobile numbers: exactly 9 digits after +994 / 994 / 0
    // Allowed prefixes: 10, 50, 51, 55, 60, 70, 77, 99
    // Never accepts more than 9 subscriber digits (12 digits total with 994, or 10 digits with leading 0)
    [GeneratedRegex(@"^(?:10|50|51|55|60|70|77|99)\d{7}$", RegexOptions.Compiled)]
    private static partial Regex NineDigitSubscriberRegex();

    public static bool TryNormalize(string? rawPhone, out string normalizedPhone, out string formattedDisplay, out string? errorMessage)
    {
        normalizedPhone = string.Empty;
        formattedDisplay = string.Empty;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(rawPhone))
        {
            errorMessage = "Əlaqə nömrəsi mütləq daxil edilməlidir.";
            return false;
        }

        // Reject any letters
        if (rawPhone.Any(char.IsLetter))
        {
            errorMessage = "Nömrədə yalnız rəqəmlər olmalıdır.";
            return false;
        }

        // Extract only digits
        var digits = new string(rawPhone.Where(char.IsDigit).ToArray());

        string subscriber9;
        if (digits.StartsWith("994"))
        {
            var after994 = digits[3..];
            // If user wrote +994 050 123 45 67 (10 digits after 994 starting with 0), strip leading 0
            if (after994.Length == 10 && after994.StartsWith('0'))
            {
                after994 = after994[1..];
            }
            subscriber9 = after994;
        }
        else if (digits.StartsWith('0'))
        {
            subscriber9 = digits[1..];
        }
        else
        {
            subscriber9 = digits;
        }

        if (subscriber9.Length > 9)
        {
            errorMessage = "Azərbaycan mobil nömrəsi +994-dən sonra 9 rəqəmdən artıq ola bilməz (məs: +994 50 123 45 67).";
            return false;
        }

        if (subscriber9.Length < 9)
        {
            errorMessage = "Azərbaycan mobil nömrəsi tam 9 rəqəmdən ibarət olmalıdır (məs: +994 50 123 45 67).";
            return false;
        }

        if (!NineDigitSubscriberRegex().IsMatch(subscriber9))
        {
            errorMessage = "Düzgün Azərbaycan operator kodu daxil edin (050, 051, 055, 070, 077, 099, 010, 060).";
            return false;
        }

        var prefix = subscriber9[..2];
        var part1 = subscriber9[2..5];
        var part2 = subscriber9[5..7];
        var part3 = subscriber9[7..9];

        if (part1 == "000" && part2 == "00" && part3 == "00")
        {
            errorMessage = "Zəhmət olmasa real Azərbaycan mobil nömrəsi daxil edin.";
            return false;
        }

        normalizedPhone = $"+994{prefix}{part1}{part2}{part3}";
        formattedDisplay = $"+994 ({prefix}) {part1}-{part2}-{part3}";
        return true;
    }
}
