using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Users;

/// <summary>
/// Сессия — вход с одного устройства. Она же «семейство» refresh-токенов:
/// при повторе старого токена отзывается вся сессия целиком.
/// </summary>
public sealed class Session : Entity
{
    public const int UserAgentMaxLength = 256;
    public const int IpAddressMaxLength = 64;

    private Session()
    {
    }

    private Session(Guid userId, string authMethod, DateTimeOffset now, DateTimeOffset expiresAt, string? userAgent, string? ipAddress)
    {
        UserId = userId;
        AuthMethod = authMethod;
        CreatedAt = now;
        LastSeenAt = now;
        ExpiresAt = expiresAt;
        UserAgent = Truncate(userAgent, UserAgentMaxLength);
        IpAddress = Truncate(ipAddress, IpAddressMaxLength);
    }

    public Guid UserId { get; private set; }

    /// <summary><see cref="AuthMethods.Password"/>, <see cref="AuthMethods.Google"/> или <see cref="AuthMethods.MultiFactor"/>.</summary>
    public string AuthMethod { get; private set; } = AuthMethods.Password;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    /// <summary>Жёсткий срок жизни: после него нужен новый вход, сколько бы раз ни обновляли токен.</summary>
    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public string? RevokeReason { get; private set; }

    public string? UserAgent { get; private set; }

    public string? IpAddress { get; private set; }

    public static Session Start(
        Guid userId,
        string authMethod,
        DateTimeOffset now,
        TimeSpan maxLifetime,
        string? userAgent,
        string? ipAddress)
    {
        if (authMethod is not (AuthMethods.Password or AuthMethods.Google or AuthMethods.MultiFactor))
        {
            throw new ArgumentException("Неизвестный способ входа.", nameof(authMethod));
        }

        return new Session(userId, authMethod, now, now + maxLifetime, userAgent, ipAddress);
    }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;

    public void Touch(DateTimeOffset now) => LastSeenAt = now;

    public void Revoke(DateTimeOffset now, string reason)
    {
        RevokedAt ??= now;
        RevokeReason ??= reason;
    }

    private static string? Truncate(string? value, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length <= maxLength ? value : value[..maxLength];
}

/// <summary>Значения claim <c>amr</c> в access-токене.</summary>
public static class AuthMethods
{
    public const string Password = "pwd";
    public const string MultiFactor = "mfa";
    public const string Google = "google";
}

/// <summary>Причины отзыва сессии — для журнала и разбора инцидентов.</summary>
public static class SessionRevokeReasons
{
    public const string Logout = "logout";
    public const string LogoutAll = "logout_all";
    public const string RevokedByUser = "revoked_by_user";
    public const string PasswordChanged = "password_changed";
    public const string PasswordReset = "password_reset";
    public const string RefreshTokenReuse = "refresh_token_reuse";
    public const string EmailChanged = "email_changed";
    public const string AccountDeleted = "account_deleted";
}
