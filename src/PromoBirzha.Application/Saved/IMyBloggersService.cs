using PromoBirzha.Application.Catalog;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Application.Reviews;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Saved;

/// <summary>
/// «Мой блогер»: в избранном (<c>savedAt</c>) или уже выполнял заказ смотрящего (<c>dealsTogether</c>), или и то и другое.
/// <c>channel</c> и <c>price</c> — основной аккаунт и его самая низкая цена (у основного нет цен — аккаунт, где они есть);
/// null — площадок или цен сейчас нет. <c>lastOrderId</c> — последний выполненный заказ, его можно повторить.
/// </summary>
public sealed record MyBloggerResponse(
    Guid ProfileId,
    string DisplayName,
    string Niche,
    string? City,
    string? AvatarUrl,
    CatalogChannelResponse? Channel,
    PriceResponse? Price,
    DateOnly? NextFreeDate,
    TrustResponse Trust,
    DateTime? SavedAt,
    int DealsTogether,
    Guid? LastOrderId,
    DateOnly? LastOrderOn);

/// <summary>Избранные блогеры и те, с кем заказчик уже работал (ADR 0037). Список виден только ему.</summary>
public interface IMyBloggersService
{
    Task<IReadOnlyList<MyBloggerResponse>> ListAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Id избранных профилей — чтобы отметить их в каталоге: сам каталог общий для всех и кэшируется.</summary>
    Task<IReadOnlyList<Guid>> SavedIdsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Добавить в избранное. Повтор ничего не меняет.</summary>
    Task<Result> SaveAsync(Guid userId, Guid profileId, CancellationToken cancellationToken);

    /// <summary>Убрать из избранного. Блогера там нет — тоже успех.</summary>
    Task RemoveAsync(Guid userId, Guid profileId, CancellationToken cancellationToken);
}
