using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bagevim.Api.Models;

namespace Bagevim.Api.Services;

public class JwtTokenService
{
    private readonly byte[] _secretKey;

    public JwtTokenService(IConfiguration config, IHostEnvironment? env = null)
    {
        var envSecret = Environment.GetEnvironmentVariable("JWT_SECRET");
        var cfgSecret = config["Jwt:Secret"];

        if (!string.IsNullOrWhiteSpace(envSecret) && envSecret.Length >= 24)
        {
            _secretKey = Encoding.UTF8.GetBytes(envSecret);
        }
        else if (env?.IsProduction() == true)
        {
            // Never fall back to a hardcoded source-code secret in production
            _secretKey = RandomNumberGenerator.GetBytes(32);
        }
        else
        {
            var fallback = !string.IsNullOrWhiteSpace(cfgSecret)
                ? cfgSecret
                : "BagevimAz_DevOnly_SigningKey_ChangeInProd_2026";
            _secretKey = Encoding.UTF8.GetBytes(fallback);
        }
    }

    public (string Token, DateTime ExpiresAtUtc) GenerateToken(UserAccount user)
    {
        var expiresAt = DateTime.UtcNow.AddDays(14);
        var headerJson = JsonSerializer.Serialize(new { alg = "HS256", typ = "JWT" });
        var payloadJson = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["sub"] = user.Id,
            ["email"] = user.Email,
            ["phone"] = user.PhoneNormalized,
            ["name"] = user.FullName,
            ["role"] = user.Role,
            ["verified"] = user.IsEmailVerified,
            ["exp"] = new DateTimeOffset(expiresAt).ToUnixTimeSeconds()
        });

        var headerBase64 = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));
        var payloadBase64 = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
        var unsignedToken = $"{headerBase64}.{payloadBase64}";

        var signature = ComputeHmacSha256(unsignedToken);
        return ($"{unsignedToken}.{signature}", expiresAt);
    }

    public string? ValidateTokenAndGetUserId(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;

        var cleanToken = token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? token["Bearer ".Length..].Trim()
            : token.Trim();

        var parts = cleanToken.Split('.');
        if (parts.Length != 3) return null;

        var unsignedToken = $"{parts[0]}.{parts[1]}";
        var expectedSignature = ComputeHmacSha256(unsignedToken);

        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(parts[2]),
                Encoding.UTF8.GetBytes(expectedSignature)))
        {
            return null;
        }

        try
        {
            // Enforce strict HS256 algorithm check (blocks alg:none / algorithm confusion)
            var headerBytes = Base64UrlDecode(parts[0]);
            using var headerDoc = JsonDocument.Parse(headerBytes);
            if (!headerDoc.RootElement.TryGetProperty("alg", out var algProp) ||
                !string.Equals(algProp.GetString(), "HS256", StringComparison.Ordinal))
            {
                return null;
            }

            var payloadBytes = Base64UrlDecode(parts[1]);
            using var doc = JsonDocument.Parse(payloadBytes);
            var root = doc.RootElement;

            // Require exp claim on every token
            if (!root.TryGetProperty("exp", out var expProp))
            {
                return null;
            }

            var expUnix = expProp.GetInt64();
            if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > expUnix)
            {
                return null; // Token expired
            }

            return root.TryGetProperty("sub", out var subProp) ? subProp.GetString() : null;
        }
        catch
        {
            return null;
        }
    }

    public static bool FixedTimeEqualsString(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        var aBytes = Encoding.UTF8.GetBytes(a);
        var bBytes = Encoding.UTF8.GetBytes(b);
        return CryptographicOperations.FixedTimeEquals(aBytes, bBytes);
    }

    public static (string Hash, string Salt) HashPassword(string password)
    {
        var saltBytes = RandomNumberGenerator.GetBytes(16);
        var salt = Convert.ToBase64String(saltBytes);
        var hashBytes = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            saltBytes,
            iterations: 100_000,
            HashAlgorithmName.SHA256,
            outputLength: 32);
        return (Convert.ToBase64String(hashBytes), salt);
    }

    public static bool VerifyPassword(string password, string storedHash, string storedSalt)
    {
        try
        {
            var saltBytes = Convert.FromBase64String(storedSalt);
            var expectedBytes = Convert.FromBase64String(storedHash);
            var actualBytes = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(password),
                saltBytes,
                iterations: 100_000,
                HashAlgorithmName.SHA256,
                outputLength: 32);

            return CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);
        }
        catch
        {
            return false;
        }
    }

    private string ComputeHmacSha256(string input)
    {
        using var hmac = new HMACSHA256(_secretKey);
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(input));
        return Base64UrlEncode(hash);
    }

    private static string Base64UrlEncode(byte[] input)
    {
        return Convert.ToBase64String(input)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static byte[] Base64UrlDecode(string input)
    {
        var padded = input.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }
        return Convert.FromBase64String(padded);
    }
}
