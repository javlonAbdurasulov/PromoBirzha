using System.ComponentModel.DataAnnotations;

namespace PromoBirzha.Infrastructure.Identity;

/// <summary>
/// Настройки входа. Ключ подписи JWT в git не попадает: в проде — переменная окружения
/// <c>Auth__SigningKey</c> (base64, не меньше 32 байт). Локально и в тестах, если ключ не задан,
/// при старте создаётся случайный: после перезапуска access-токены просто обновятся через refresh.
/// </summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public const int MinSigningKeyBytes = 32;

    [Required]
    public string Issuer { get; set; } = "promobirzha-api";

    [Required]
    public string Audience { get; set; } = "promobirzha-web";

    public string SigningKey { get; set; } = string.Empty;

    [TimeSpanRange("00:01:00", "00:15:00")]
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(10);

    [TimeSpanRange("01:00:00", "90.00:00:00")]
    public TimeSpan RefreshTokenLifetime { get; set; } = TimeSpan.FromDays(14);

    [TimeSpanRange("01:00:00", "180.00:00:00")]
    public TimeSpan SessionMaxLifetime { get; set; } = TimeSpan.FromDays(60);

    /// <summary>Окно на гонку вкладок: старый refresh-токен, пришедший повторно в это окно, не считается кражей.</summary>
    [TimeSpanRange("00:00:00", "00:01:00")]
    public TimeSpan RefreshReuseGracePeriod { get; set; } = TimeSpan.FromSeconds(20);

    [Range(3, 20)]
    public int MaxFailedLoginAttempts { get; set; } = 5;

    [TimeSpanRange("00:01:00", "1.00:00:00")]
    public TimeSpan LockoutDuration { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Проверять новый пароль по базе утёкших паролей (Have I Been Pwned, k-анонимность). Выключать — только без интернета.</summary>
    public bool CheckBreachedPasswords { get; set; } = true;

    [TimeSpanRange("00:10:00", "7.00:00:00")]
    public TimeSpan EmailConfirmationLifetime { get; set; } = TimeSpan.FromHours(24);

    [TimeSpanRange("00:05:00", "02:00:00")]
    public TimeSpan PasswordResetLifetime { get; set; } = TimeSpan.FromMinutes(30);

    [TimeSpanRange("00:10:00", "2.00:00:00")]
    public TimeSpan EmailChangeLifetime { get; set; } = TimeSpan.FromHours(2);

    [TimeSpanRange("00:01:00", "00:15:00")]
    public TimeSpan LoginChallengeLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Адрес фронтенда для ссылок в письмах.</summary>
    [Required]
    [Url]
    public string FrontendBaseUrl { get; set; } = "http://localhost:5173";

    /// <summary>Как сервис называется в приложении-аутентификаторе.</summary>
    [Required]
    public string TotpIssuer { get; set; } = "PromoBirzha";

    public byte[] GetSigningKeyBytes()
    {
        try
        {
            return Convert.FromBase64String(SigningKey);
        }
        catch (FormatException)
        {
            return [];
        }
    }
}

/// <summary>Действующие версии документов. Новая версия — новое согласие при следующем входе (фаза 1б).</summary>
public sealed class LegalOptions
{
    public const string SectionName = "Legal";

    [Required]
    [MaxLength(Domain.Users.UserConsent.VersionMaxLength)]
    public string TermsVersion { get; set; } = string.Empty;

    [Required]
    [MaxLength(Domain.Users.UserConsent.VersionMaxLength)]
    public string PrivacyVersion { get; set; } = string.Empty;
}
