using System.Text.Json.Serialization;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Profiles;

namespace PromoBirzha.Application.Catalog;

[JsonConverter(typeof(CamelCaseEnumConverter<CatalogSort>))]
public enum CatalogSort
{
    /// <summary>Сначала подтверждённые аккаунты, затем более проверенные охваты, затем больше просмотров.</summary>
    Recommended = 1,

    PriceAsc = 2,

    ViewsDesc = 3,

    SubscribersDesc = 4,
}

/// <summary>
/// Фильтры каталога из строки запроса. Всё — строки: разбор и сообщения об ошибках по полям
/// делает сервис, чтобы на «?minViews=abc» пришёл понятный 400 с полем, а не пустой ответ.
/// </summary>
public sealed class CatalogQuery
{
    /// <summary>Площадка: telegram, instagram, tikTok, youTube. По умолчанию telegram.</summary>
    public string? Platform { get; set; }

    /// <summary>Формат: post, story, video. По умолчанию — первый формат площадки.</summary>
    public string? Format { get; set; }

    /// <summary>Поиск по имени, заголовку профиля и имени аккаунта.</summary>
    public string? Q { get; set; }

    /// <summary>Тематика из общего списка (lifestyle, food, …): блогеры, у которых она выбрана.</summary>
    public string? Topic { get; set; }

    /// <summary>Язык контента: uzbek, russian, english (ADR 0029).</summary>
    public string? Language { get; set; }

    public string? City { get; set; }

    /// <summary>Не меньше стольких средних просмотров одной публикации.</summary>
    public string? MinViews { get; set; }

    public string? MinSubscribers { get; set; }

    /// <summary>Цена выбранного формата не выше — в минимальных единицах валюты рынка, строкой (как MoneyDto.amount).</summary>
    public string? MaxPrice { get; set; }

    /// <summary>Есть свободный день в периоде с freeFrom по freeTo (yyyy-MM-dd, включительно).</summary>
    public string? FreeFrom { get; set; }

    public string? FreeTo { get; set; }

    /// <summary>Только аккаунты, владение которыми подтвердил модератор.</summary>
    public string? VerifiedOnly { get; set; }

    /// <summary>recommended (по умолчанию), priceAsc, viewsDesc, subscribersDesc.</summary>
    public string? Sort { get; set; }

    /// <summary>Номер страницы с 1.</summary>
    public string? Page { get; set; }

    /// <summary>Строк на странице: 1–20, по умолчанию 20.</summary>
    public string? PageSize { get; set; }
}

/// <summary>Площадка блогера в строке каталога — ровно та, по которой искали.</summary>
public sealed record CatalogChannelResponse(
    PlatformCode Platform,
    string Handle,
    string Url,
    long Subscribers,
    long? AverageViews,
    int? StatsPeriodDays,
    StatsLevel StatsLevel,
    bool OwnershipVerified);

/// <summary>
/// Строка каталога: кто → охват → цена выбранного формата и ближайшая свободная дата.
/// Одна строка — один блогер; если у него несколько аккаунтов на площадке, берётся подтверждённый и с большим охватом.
/// <c>badges</c> — значки, которые видит заказчик: reliable, fastResponder (ADR 0028).
/// </summary>
public sealed record CatalogItemResponse(
    Guid ProfileId,
    string DisplayName,
    string Niche,
    IReadOnlyList<TopicCode> Topics,
    string? City,
    CatalogChannelResponse Channel,
    PriceResponse Price,
    DateOnly? NextFreeDate,
    Reviews.TrustResponse Trust,
    string? AvatarUrl = null,
    IReadOnlyList<Stats.BadgeCode>? Badges = null);

/// <summary>
/// Страница каталога. <c>platform</c> и <c>format</c> — применённые значения (с учётом умолчаний),
/// чтобы фронт показал, что именно выбрано.
/// </summary>
public sealed record CatalogPageResponse(
    IReadOnlyList<CatalogItemResponse> Items,
    int Total,
    int Page,
    int PageSize,
    PlatformCode Platform,
    AdFormatCode Format,
    CatalogSort Sort);

public sealed record FacetValue(string Value, int Count);

/// <summary>Подсказки для фильтров на площадке: самые частые города и тематики среди блогеров с ценой.</summary>
public sealed record CatalogFacetsResponse(PlatformCode Platform, IReadOnlyList<FacetValue> Cities, IReadOnlyList<FacetValue> Niches);
