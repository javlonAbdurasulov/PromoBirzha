using System.Text.Json.Serialization;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Profiles;

namespace PromoBirzha.Application.Stats;

/// <summary>
/// Значки блогера (ADR 0028). Каждый — с понятным правилом, которое видно в кабинете:
/// firstDeal, tenDeals, fiftyDeals — завершённые сделки; reliable — 5+ сделок и ни одного спора за 180 дней;
/// fastResponder — за 90 дней ответил хотя бы на 3 заявки, обычно (медиана) быстрее 6 часов; verifiedAccount — модератор подтвердил аккаунт.
/// Заказчик видит только reliable и fastResponder.
/// </summary>
[JsonConverter(typeof(CamelCaseEnumConverter<BadgeCode>))]
public enum BadgeCode
{
    FirstDeal = 1,
    TenDeals = 2,
    FiftyDeals = 3,
    Reliable = 4,
    FastResponder = 5,
    VerifiedAccount = 6,
}

/// <summary>Уровень блогера: newcomer — меньше 3 сделок; experienced — от 3; pro — от 15 сделок и рейтинг от 4,5 по 5+ отзывам.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<LevelCode>))]
public enum LevelCode
{
    Newcomer = 1,
    Experienced = 2,
    Pro = 3,
}

/// <summary>Цифры площадки целиком: сколько блогеров в каталоге, сколько сделок завершено, сколько блогеры получили через сайт.</summary>
public sealed record SiteCountersResponse(int Bloggers, int CompletedDeals, MoneyDto EarnedOnline);

/// <summary>Блогер в подборке на главной: основной @аккаунт, площадка, подписчики, тематики.</summary>
public sealed record BloggerHighlightResponse(
    Guid ProfileId,
    string Handle,
    PlatformCode Platform,
    long Subscribers,
    IReadOnlyList<TopicCode> Topics,
    string? City,
    string? AvatarUrl);

/// <summary>Лидер: столько сделок завершил за период подборки.</summary>
public sealed record LeaderResponse(BloggerHighlightResponse Blogger, int Deals);

public sealed record TopicLeadersResponse(TopicCode Topic, IReadOnlyList<LeaderResponse> Leaders);

/// <summary>Быстро отвечает: обычное время ответа на заявку (медиана, минуты) и по скольким заявкам посчитано.</summary>
public sealed record FastResponderResponse(BloggerHighlightResponse Blogger, int MedianMinutes, int Answered);

public sealed record NewcomerResponse(BloggerHighlightResponse Blogger, DateOnly JoinedOn);

/// <summary>Тематика и сколько раз её выбирали в фильтре каталога за период.</summary>
public sealed record PopularTopicResponse(TopicCode Topic, int Searches);

/// <summary>
/// Подборки и цифры для главной. Пересчитываются раз в час (<c>calculatedAt</c>), периоды — в днях рядом с каждой подборкой.
/// </summary>
public sealed record HomeStatsResponse(
    DateTimeOffset CalculatedAt,
    SiteCountersResponse Counters,
    int LeadersPeriodDays,
    IReadOnlyList<LeaderResponse> Leaders,
    IReadOnlyList<TopicLeadersResponse> TopicLeaders,
    int ResponsePeriodDays,
    IReadOnlyList<FastResponderResponse> FastResponders,
    int NewcomersPeriodDays,
    IReadOnlyList<NewcomerResponse> Newcomers,
    int PopularPeriodDays,
    IReadOnlyList<PopularTopicResponse> PopularTopics);

/// <summary>Место в каталоге при обычном порядке «Сначала проверенные»: на площадке и формате и, если выбрана, в первой тематике.</summary>
public sealed record SearchPlaceResponse(
    PlatformCode Platform,
    AdFormatCode Format,
    int Place,
    int Total,
    TopicCode? Topic,
    int? TopicPlace,
    int? TopicTotal);

/// <summary>Значок: получен ли и, для значков по счёту, сколько уже есть из скольких нужно.</summary>
public sealed record BadgeResponse(BadgeCode Code, bool Earned, int? Progress, int? Goal);

/// <summary>Уровень и что нужно для следующего: сделок осталось, рейтинг и число отзывов (для «Профи»).</summary>
public sealed record LevelResponse(
    LevelCode Code,
    int CompletedDeals,
    decimal? Rating,
    int Reviews,
    LevelCode? Next,
    int? DealsToNext,
    decimal? RatingForNext,
    int? ReviewsForNext);

/// <summary>
/// Цены у похожих блогеров: та же площадка и формат, подписчиков от половины до двух раз больше.
/// Средняя половина цен (от четверти до трёх четвертей), только если похожих не меньше 5.
/// </summary>
public sealed record PriceHintResponse(
    Guid ChannelId,
    AdFormatCode Format,
    MoneyDto From,
    MoneyDto To,
    int Bloggers,
    long SubscribersFrom,
    long SubscribersTo);

/// <summary>
/// Кабинет блогера: интерес к профилю за <c>periodDays</c> дней, место в поиске, значки, уровень, подсказки цены.
/// <c>countersAvailable</c> = false — счётчики просмотров временно недоступны (цифры не показываем, а не пишем 0).
/// </summary>
public sealed record BloggerInsightsResponse(
    int PeriodDays,
    bool CountersAvailable,
    long ProfileVisitors,
    long SearchImpressions,
    SearchPlaceResponse? Place,
    IReadOnlyList<BadgeResponse> Badges,
    LevelResponse Level,
    IReadOnlyList<PriceHintResponse> PriceHints);
