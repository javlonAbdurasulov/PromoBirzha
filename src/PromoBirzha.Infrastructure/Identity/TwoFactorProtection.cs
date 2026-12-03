using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace PromoBirzha.Infrastructure.Identity;

/// <summary>
/// Шифрование секрета TOTP в базе и подписанный токен второго шага входа (ASP.NET Core Data Protection).
/// Утечка таблицы users не даёт генерировать коды: секрет без ключей Data Protection бесполезен.
/// </summary>
public sealed class TwoFactorProtection(IDataProtectionProvider provider)
{
    private readonly IDataProtector _secrets = provider.CreateProtector("PromoBirzha.Auth.TotpSecret.v1");

    private readonly ITimeLimitedDataProtector _challenges =
        provider.CreateProtector("PromoBirzha.Auth.LoginChallenge.v1").ToTimeLimitedDataProtector();

    public string ProtectSecret(byte[] secret) => _secrets.Protect(Convert.ToBase64String(secret));

    public byte[] UnprotectSecret(string protectedSecret) => Convert.FromBase64String(_secrets.Unprotect(protectedSecret));

    public string CreateChallenge(Guid userId, Guid securityStamp, TimeSpan lifetime) =>
        _challenges.Protect(string.Create(CultureInfo.InvariantCulture, $"{userId:N}.{securityStamp:N}"), lifetime);

    /// <summary>Пустой результат, если токен подделан, повреждён или просрочен.</summary>
    public (Guid UserId, Guid SecurityStamp)? ReadChallenge(string? challenge)
    {
        if (string.IsNullOrWhiteSpace(challenge))
        {
            return null;
        }

        try
        {
            var payload = _challenges.Unprotect(challenge, out _);
            var parts = payload.Split('.');
            if (parts.Length == 2
                && Guid.TryParseExact(parts[0], "N", out var userId)
                && Guid.TryParseExact(parts[1], "N", out var stamp))
            {
                return (userId, stamp);
            }
        }
        catch (CryptographicException)
        {
            // Подделанный или просроченный токен — то же самое, что его отсутствие.
        }
        catch (FormatException)
        {
        }

        return null;
    }
}
