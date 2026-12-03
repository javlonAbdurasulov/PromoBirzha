using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Users;

/// <summary>
/// Refresh-токен. В базе только SHA-256 от значения: утечка таблицы не даёт войти.
/// Каждый токен одноразовый — при обновлении выдаётся следующий (ротация).
/// </summary>
public sealed class RefreshToken : Entity
{
    private RefreshToken()
    {
    }

    private RefreshToken(Guid sessionId, string tokenHash, DateTimeOffset now, DateTimeOffset expiresAt)
    {
        SessionId = sessionId;
        TokenHash = tokenHash;
        CreatedAt = now;
        ExpiresAt = expiresAt;
    }

    public Guid SessionId { get; private set; }

    public string TokenHash { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    /// <summary>Когда токен обменяли на следующий. Второй обмен — признак кражи.</summary>
    public DateTimeOffset? UsedAt { get; private set; }

    public static RefreshToken Issue(Guid sessionId, string tokenHash, DateTimeOffset now, DateTimeOffset expiresAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);
        return new RefreshToken(sessionId, tokenHash, now, expiresAt);
    }

    public bool IsExpired(DateTimeOffset now) => ExpiresAt <= now;
}
