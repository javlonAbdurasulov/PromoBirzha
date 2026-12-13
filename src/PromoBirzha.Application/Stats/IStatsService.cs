using PromoBirzha.Application.Catalog;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Stats;

/// <summary>
/// Статистика и мотивация (ADR 0028): подборки главной и значки — из снимка, который пересчитывается раз в час;
/// просмотры профиля, показы в поиске и выбор тематик — счётчики в Redis. Redis недоступен — сайт работает, счётчики молчат.
/// </summary>
public interface IStatsService
{
    Task<HomeStatsResponse> GetHomeAsync(CancellationToken cancellationToken);

    Task<Result<BloggerInsightsResponse>> GetInsightsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Значки, которые видит заказчик: reliable, fastResponder.</summary>
    Task<IReadOnlyList<BadgeCode>> PublicBadgesAsync(Guid profileId, CancellationToken cancellationToken);

    /// <summary>Тот же каталог со значками у каждой строки.</summary>
    Task<CatalogPageResponse> WithBadgesAsync(CatalogPageResponse page, CancellationToken cancellationToken);

    /// <summary>
    /// Профиль открыли. Один посетитель за день считается один раз; свой профиль блогер не накручивает.
    /// <paramref name="visitor"/> — вход (id пользователя) или адрес и браузер; хранится только хэш.
    /// </summary>
    Task<Result> RecordProfileViewAsync(Guid profileId, Guid? viewerUserId, string visitor, CancellationToken cancellationToken);

    /// <summary>Страницу каталога показали человеку (не загрузили заранее): показы строкам и выбранная тематика.</summary>
    Task RecordCatalogShownAsync(CatalogPageResponse page, string? topic, CancellationToken cancellationToken);
}
