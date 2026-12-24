using PromoBirzha.Domain.Abstractions;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Profiles;

/// <summary>Блогер в избранном у заказчика — компании или другого блогера (ADR 0037). Сам блогер об этом не узнаёт.</summary>
public sealed class SavedBlogger : Entity
{
    /// <summary>Больше — уже не «мои блогеры», а копия каталога.</summary>
    public const int MaxPerUser = 200;

    private SavedBlogger()
    {
    }

    private SavedBlogger(Guid userId, Guid bloggerProfileId, DateTimeOffset now)
    {
        UserId = userId;
        BloggerProfileId = bloggerProfileId;
        CreatedAt = now;
    }

    public Guid UserId { get; private set; }

    public Guid BloggerProfileId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static SavedBlogger Create(Guid userId, Guid bloggerProfileId, DateTimeOffset now) => new(userId, bloggerProfileId, now);
}

public static class SavedBloggerErrors
{
    public static readonly Error Self = Error.Conflict("saved.self", "Это ваш собственный профиль.");

    public static readonly Error TooMany =
        Error.Conflict("saved.too_many", $"В избранном может быть не больше {SavedBlogger.MaxPerUser} блогеров. Уберите тех, кто уже не нужен.");
}
