using System.Text.Json.Serialization;
using PromoBirzha.Application.Common;

namespace PromoBirzha.Application.Profiles;

[JsonConverter(typeof(CamelCaseEnumConverter<PlatformCode>))]
public enum PlatformCode
{
    Instagram = 1,
    TikTok = 2,
    YouTube = 3,
    Telegram = 4,
}

[JsonConverter(typeof(CamelCaseEnumConverter<AdFormatCode>))]
public enum AdFormatCode
{
    Post = 1,
    Story = 2,
    Video = 3,
}

[JsonConverter(typeof(CamelCaseEnumConverter<OwnershipState>))]
public enum OwnershipState
{
    Unverified = 1,
    Pending = 2,
    Verified = 3,
    Rejected = 4,
}

/// <summary>Уровень доверия к охватам: declared, screenshots, verified, deals (docs/blogger-info-principles.md).</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<StatsLevel>))]
public enum StatsLevel
{
    Declared = 1,
    Screenshots = 2,
    Verified = 3,
    Deals = 4,
}

// ───────── Справочник ─────────

public sealed record PlatformResponse(PlatformCode Code, string Name, bool AdsAllowed, IReadOnlyList<AdFormatCode> Formats);

public sealed record MarketResponse(string Code, string Currency, IReadOnlyList<PlatformResponse> Platforms);

// ───────── Профиль блогера: запросы ─────────

/// <summary>
/// Анкета блогера. <c>version</c> — из последнего ответа: если профиль успели изменить в другой вкладке, придёт 409.
/// Пустой <c>version</c> — без проверки (первое сохранение).
/// </summary>
public sealed record SaveBloggerProfileRequest(
    string DisplayName,
    string Niche,
    string? City,
    string? About,
    string TimeZone,
    uint? Version = null);

/// <summary>
/// Площадка. <c>handle</c> — имя аккаунта или ссылка на него. Средние просмотры — за <c>statsPeriodDays</c> дней
/// по <c>statsPostsCount</c> публикациям; без периода цифра не принимается.
/// </summary>
public sealed record SaveChannelRequest(
    PlatformCode Platform,
    string Handle,
    long Subscribers,
    long? AverageViews,
    int? StatsPeriodDays,
    int? StatsPostsCount);

public sealed record PriceItemRequest(AdFormatCode Format, MoneyDto Price, int? PinHours, int? KeepDays, string? Note);

/// <summary>Прайс площадки целиком: форматы, которых нет в списке, снимаются с продажи.</summary>
public sealed record ReplacePricesRequest(IReadOnlyList<PriceItemRequest> Prices);

public sealed record DateRangeDto(DateOnly From, DateOnly To);

/// <summary>Свободные даты с сегодняшнего дня (в часовом поясе блогера) целиком.</summary>
public sealed record ReplaceAvailabilityRequest(IReadOnlyList<DateRangeDto> Ranges, uint? Version = null);

// ───────── Профиль блогера: ответы ─────────

public sealed record PriceResponse(AdFormatCode Format, MoneyDto Price, int? PinHours, int? KeepDays, string? Note);

/// <summary>
/// Охваты: подписчики и средние просмотры одной публикации за <c>statsPeriodDays</c> дней по <c>statsPostsCount</c>
/// публикациям. <c>statsLevel</c> — насколько им можно верить; показывать рядом с цифрой всегда.
/// </summary>
public sealed record ChannelStatsResponse(
    long Subscribers,
    long? AverageViews,
    int? StatsPeriodDays,
    int? StatsPostsCount,
    DateTime StatsUpdatedAt,
    StatsLevel StatsLevel);

/// <summary>Проверка владения: код для описания аккаунта виден только владельцу.</summary>
public sealed record OwnershipResponse(OwnershipState Status, string Code, DateTime? RequestedAt, string? RejectReason);

public sealed record OwnChannelResponse(
    Guid Id,
    PlatformCode Platform,
    string Handle,
    string Url,
    ChannelStatsResponse Stats,
    OwnershipResponse Ownership,
    bool AdsAllowed,
    IReadOnlyList<PriceResponse> Prices);

public sealed record OwnBloggerProfileResponse(
    Guid Id,
    string DisplayName,
    string Niche,
    string? City,
    string? About,
    string TimeZone,
    bool HasVerifiedChannel,
    IReadOnlyList<OwnChannelResponse> Channels,
    IReadOnlyList<DateRangeDto> Availability,
    uint Version);

// ───────── Публичный профиль ─────────

public sealed record PublicChannelResponse(
    PlatformCode Platform,
    string Handle,
    string Url,
    ChannelStatsResponse Stats,
    bool OwnershipVerified,
    IReadOnlyList<PriceResponse> Prices,
    Guid Id);

/// <summary>Профиль для заказчика. Цены площадок, где реклама на рынке запрещена, сюда не попадают.</summary>
public sealed record PublicBloggerProfileResponse(
    Guid Id,
    string DisplayName,
    string Niche,
    string? City,
    string? About,
    bool HasVerifiedChannel,
    IReadOnlyList<PublicChannelResponse> Channels,
    IReadOnlyList<DateRangeDto> Availability,
    Reviews.TrustResponse Trust,
    IReadOnlyList<Reviews.ReviewResponse> LatestReviews);

// ───────── Компания ─────────

public sealed record SaveCompanyProfileRequest(
    string Name,
    string Industry,
    string? Website,
    string? City,
    string? About,
    MoneyDto? TypicalBudget,
    uint? Version = null);

public sealed record CompanyProfileResponse(
    Guid Id,
    string Name,
    string Industry,
    string? Website,
    string? City,
    string? About,
    MoneyDto? TypicalBudget,
    uint Version);

// ───────── Модерация ─────────

public sealed record PendingOwnershipResponse(
    Guid ChannelId,
    Guid ProfileId,
    string DisplayName,
    PlatformCode Platform,
    string Handle,
    string Url,
    string Code,
    DateTime RequestedAt);

public sealed record RejectOwnershipRequest(string Reason);
