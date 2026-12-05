using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Users;

public enum OneTimeTokenPurpose
{
    EmailConfirmation = 1,
    PasswordReset = 2,

    /// <summary>Смена почты: ссылка уходит на новый адрес, сам адрес лежит в <see cref="OneTimeToken.NewEmail"/>.</summary>
    EmailChange = 3,

    /// <summary>Привязка Telegram: код уходит боту в /start, а не в письме.</summary>
    TelegramLink = 4,
}

/// <summary>Одноразовая ссылка из письма. Хранится только хэш, срок короткий.</summary>
public sealed class OneTimeToken : Entity
{
    private OneTimeToken()
    {
    }

    private OneTimeToken(Guid userId, OneTimeTokenPurpose purpose, string tokenHash, DateTimeOffset now, DateTimeOffset expiresAt)
    {
        UserId = userId;
        Purpose = purpose;
        TokenHash = tokenHash;
        CreatedAt = now;
        ExpiresAt = expiresAt;
    }

    public Guid UserId { get; private set; }

    public OneTimeTokenPurpose Purpose { get; private set; }

    public string TokenHash { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? UsedAt { get; private set; }

    /// <summary>Новый адрес для <see cref="OneTimeTokenPurpose.EmailChange"/>, для остальных — пусто.</summary>
    public string? NewEmail { get; private set; }

    public static OneTimeToken Issue(Guid userId, OneTimeTokenPurpose purpose, string tokenHash, DateTimeOffset now, TimeSpan lifetime)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);
        return new OneTimeToken(userId, purpose, tokenHash, now, now + lifetime);
    }

    public static OneTimeToken IssueEmailChange(Guid userId, string newEmail, string tokenHash, DateTimeOffset now, TimeSpan lifetime)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newEmail);
        var token = Issue(userId, OneTimeTokenPurpose.EmailChange, tokenHash, now, lifetime);
        token.NewEmail = newEmail;
        return token;
    }

    public bool CanBeUsed(DateTimeOffset now) => UsedAt is null && ExpiresAt > now;
}
