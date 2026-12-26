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

/// <summary>Язык контента блогера (ADR 0029): uzbek, russian, english.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<ContentLanguageCode>))]
public enum ContentLanguageCode
{
    Uzbek = 1,
    Russian = 2,
    English = 3,
}

/// <summary>
/// Блоки «О себе» кроме «Кто я» (это <c>about</c>), ADR 0029. Пустое — блок не показывается.
/// <c>audience</c> и <c>workStyle</c> — до 500 символов, <c>brands</c> и <c>notAdvertising</c> — до 300.
/// </summary>
public sealed record ProfileStoryDto(string? Audience, string? Brands, string? NotAdvertising, string? WorkStyle);

/// <summary>
/// Тематика блогера из общего списка (ADR 0026): lifestyle, beauty, fashion, food, travel, family, fitness, health,
/// humor, music, movies, education, business, tech, auto, gaming, pets, home, realEstate, cityNews.
/// </summary>
[JsonConverter(typeof(CamelCaseEnumConverter<TopicCode>))]
public enum TopicCode
{
    Lifestyle = 1,
    Beauty = 2,
    Fashion = 3,
    Food = 4,
    Travel = 5,
    Family = 6,
    Fitness = 7,
    Health = 8,
    Humor = 9,
    Music = 10,
    Movies = 11,
    Education = 12,
    Business = 13,
    Tech = 14,
    Auto = 15,
    Gaming = 16,
    Pets = 17,
    Home = 18,
    RealEstate = 19,
    CityNews = 20,
}

// ───────── Справочник ─────────

public sealed record PlatformResponse(PlatformCode Code, string Name, bool AdsAllowed, IReadOnlyList<AdFormatCode> Formats);

public sealed record MarketResponse(string Code, string Currency, IReadOnlyList<PlatformResponse> Platforms);

// ───────── Профиль блогера: запросы ─────────

/// <summary>
/// Анкета блогера. <c>version</c> — из последнего ответа: если профиль успели изменить в другой вкладке, придёт 409.
/// Пустой <c>version</c> — без проверки (первое сохранение).
/// </summary>
/// <summary>
/// <c>phone</c> — телефон для связи (+998 и 9 цифр): нужен, чтобы самому заказывать рекламу.
/// <c>niche</c> — заголовок профиля своими словами. <c>topics</c> — 1–3 тематики из общего списка (ADR 0026);
/// не передано — тематики не меняются (старые клиенты).
/// </summary>
public sealed record SaveBloggerProfileRequest(
    string DisplayName,
    string Niche,
    string? City,
    string? About,
    uint? Version = null,
    string? Phone = null,
    IReadOnlyList<TopicCode>? Topics = null,
    IReadOnlyList<ContentLanguageCode>? Languages = null,
    ProfileStoryDto? Story = null);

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

/// <summary>
/// Цена формата. <c>price</c> — полная цена. <c>cash</c> — сколько из неё блогер берёт наличными у компании, вне платформы;
/// не указано или 0 — всё через сайт. Через сайт должно остаться не меньше сбора платформы.
/// </summary>
/// <c>dailyLimit</c> — сколько реклам этого формата в этом аккаунте блогер берёт в день (1–20, по умолчанию 1).
public sealed record PriceItemRequest(AdFormatCode Format, MoneyDto Price, int? PinHours, int? KeepDays, string? Note, MoneyDto? Cash = null, int? DailyLimit = null, string? ExampleUrl = null);

/// <summary>Прайс площадки целиком: форматы, которых нет в списке, снимаются с продажи.</summary>
public sealed record ReplacePricesRequest(IReadOnlyList<PriceItemRequest> Prices);

public sealed record DateRangeDto(DateOnly From, DateOnly To);

/// <summary>
/// Свободные даты площадок (ADR 0033): одни и те же периоды — указанным площадкам. <c>channelIds</c> не передан или пуст —
/// всем площадкам блогера («применить ко всем»).
/// </summary>
public sealed record ReplaceAvailabilityRequest(IReadOnlyList<DateRangeDto> Ranges, uint? Version = null, IReadOnlyList<Guid>? ChannelIds = null);

// ───────── Профиль блогера: ответы ─────────

/// <summary>
/// Цена формата. <c>price</c> — полная цена; <c>cash</c> — её наличная часть (null — всё через сайт);
/// <c>online</c> — сколько компания платит через сайт (столько спишется с баланса при заказе).
/// </summary>
/// <c>dailyLimit</c> — сколько реклам этого формата в день (слоты).
/// <c>exampleUrl</c> — пример такого размещения у блогера, ссылка на публикацию той же площадки (ADR 0030); в интерфейсе
/// больше не показывается (решение владельца 13.12), поле осталось до миграции, которая уберёт столбец.
/// <c>dayLimits</c> — дни с сегодняшнего, где «реклам в день» не такое, как <c>dailyLimit</c>.
public sealed record PriceResponse(AdFormatCode Format, MoneyDto Price, int? PinHours, int? KeepDays, string? Note, MoneyDto? Cash = null, MoneyDto? Online = null, int DailyLimit = 1, string? ExampleUrl = null, IReadOnlyList<DayLimitDto>? DayLimits = null);

/// <summary>Особое число «реклам в день» на один день.</summary>
public sealed record DayLimitDto(DateOnly Day, int DailyLimit);

/// <summary>
/// «Реклам в день» на выбранные дни для формата площадки. <c>dailyLimit</c> = null — как в прайсе.
/// Дни — с сегодняшнего (по Ташкенту), не дальше чем на год вперёд.
/// </summary>
public sealed record SetDayLimitRequest(Guid ChannelId, AdFormatCode Format, IReadOnlyList<DateOnly> Days, int? DailyLimit, uint? Version = null);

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

/// <summary><c>latestStatsReview</c> — последняя заявка на проверку статистики по скриншотам, если была.</summary>
public sealed record OwnChannelResponse(
    Guid Id,
    PlatformCode Platform,
    string Handle,
    string Url,
    ChannelStatsResponse Stats,
    OwnershipResponse Ownership,
    bool AdsAllowed,
    IReadOnlyList<PriceResponse> Prices,
    StatsReviewResponse? LatestStatsReview = null,
    ChannelAudienceResponse? Audience = null,
    IReadOnlyList<DateRangeDto>? Availability = null);

public sealed record OwnBloggerProfileResponse(
    Guid Id,
    string DisplayName,
    string Niche,
    IReadOnlyList<TopicCode> Topics,
    string? City,
    string? About,
    bool HasVerifiedChannel,
    IReadOnlyList<OwnChannelResponse> Channels,
    IReadOnlyList<DateRangeDto> Availability,
    uint Version,
    string? AvatarUrl = null,
    string? CoverUrl = null,
    Guid? PrimaryChannelId = null,
    bool PrimaryChannelChosen = false,
    string? Phone = null,
    IReadOnlyList<ContentLanguageCode>? Languages = null,
    ProfileStoryDto? Story = null,
    IReadOnlyList<GalleryImageDto>? Gallery = null,
    string? IntroVideoUrl = null);

/// <summary>Какую площадку показывать как основной аккаунт блогера.</summary>
public sealed record SetPrimaryChannelRequest(Guid ChannelId);

// ───────── Публичный профиль ─────────

public sealed record PublicChannelResponse(
    PlatformCode Platform,
    string Handle,
    string Url,
    ChannelStatsResponse Stats,
    bool OwnershipVerified,
    IReadOnlyList<PriceResponse> Prices,
    Guid Id,
    ChannelAudienceResponse? Audience = null,
    IReadOnlyList<DateRangeDto>? Availability = null);

/// <summary>Профиль для заказчика. Цены площадок, где реклама на рынке запрещена, сюда не попадают.</summary>
public sealed record PublicBloggerProfileResponse(
    Guid Id,
    string DisplayName,
    string Niche,
    IReadOnlyList<TopicCode> Topics,
    string? City,
    string? About,
    bool HasVerifiedChannel,
    IReadOnlyList<PublicChannelResponse> Channels,
    IReadOnlyList<DateRangeDto> Availability,
    Reviews.TrustResponse Trust,
    IReadOnlyList<Reviews.ReviewResponse> LatestReviews,
    string? AvatarUrl = null,
    string? CoverUrl = null,
    Guid? PrimaryChannelId = null,
    IReadOnlyList<BookedSlotsDto>? Booked = null,
    IReadOnlyList<Stats.BadgeCode>? Badges = null,
    IReadOnlyList<ContentLanguageCode>? Languages = null,
    ProfileStoryDto? Story = null,
    IReadOnlyList<PortfolioItemResponse>? Portfolio = null,
    IReadOnlyList<string>? Gallery = null,
    string? IntroVideoUrl = null);

// ───────── Галерея, видео-визитка, аудитория (ADR 0030) ─────────

/// <summary>Скриншот в галерее: id файла (чтобы убрать или переставить) и адрес.</summary>
public sealed record GalleryImageDto(Guid FileId, string Url);

/// <summary>Галерея целиком, в порядке показа: до 5 проверенных файлов назначения gallery.</summary>
public sealed record SetGalleryRequest(IReadOnlyList<Guid> FileIds);

public sealed record AudienceCityDto(string Name, int Percent);

/// <summary>Язык подписчиков Telegram-канала, как в разделе «Языки» его статистики; остальные — «other».</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<AudienceLanguageCode>))]
public enum AudienceLanguageCode
{
    Uzbek = 1,
    Russian = 2,
    English = 3,
    Other = 4,
}

public sealed record AudienceLanguageDto(AudienceLanguageCode Language, int Percent);

/// <summary>
/// Аудитория аккаунта — что показывает статистика площадки (ADR 0033).
/// Instagram, TikTok, YouTube: <c>femalePercent</c> — доля женщин (мужчины — остальное); <c>ages</c> — доли возрастных
/// групп площадки по порядку (Instagram и YouTube: 13–17, 18–24, 25–34, 35–44, 45–54, 55–64, 65+; TikTok: 18–24, 25–34,
/// 35–44, 45–54, 55+), пусто — не указаны; до трёх городов с долей. Telegram: только <c>languages</c> — пол, возраст
/// и города Telegram не показывает. <c>ageGroups</c> — только в ответе: подписи к <c>ages</c>.
/// </summary>
public sealed record AudienceDto(
    int? FemalePercent,
    IReadOnlyList<int>? Ages = null,
    IReadOnlyList<AudienceCityDto>? Cities = null,
    IReadOnlyList<AudienceLanguageDto>? Languages = null,
    IReadOnlyList<string>? AgeGroups = null);

/// <summary>Аудитория и насколько ей верить: declared — со слов блогера, screenshots — модератор сверил со скриншотами.</summary>
public sealed record ChannelAudienceResponse(AudienceDto Audience, StatsLevel Level, DateTime UpdatedAt);

/// <summary>Указать аудиторию аккаунта (со слов блогера); null — убрать.</summary>
public sealed record SetAudienceRequest(AudienceDto? Audience);

// ───────── Портфолио (ADR 0029) ─────────

/// <summary>
/// Работа в портфолио. <c>fromDeal</c> — взята из завершённой сделки на сайте (<c>dealOn</c> — день завершения):
/// ссылку на пост приняла компания. <c>caption</c> — комментарий блогера, пустая строка — не написал. <c>views</c> — просмотры публикации со слов блогера.
/// </summary>
public sealed record PortfolioItemResponse(
    Guid Id,
    string Url,
    PlatformCode Platform,
    string Caption,
    long? Views,
    string? CoverUrl,
    bool FromDeal,
    DateOnly? DealOn);

/// <summary>Своя работа: ссылка https на пост, рилс или видео в Telegram, Instagram, TikTok или YouTube.</summary>
public sealed record AddPortfolioItemRequest(string Url, string? Caption = null, long? Views = null);

/// <summary>Изменить комментарий и просмотры. Ссылку не меняют — проще удалить и добавить заново.</summary>
public sealed record UpdatePortfolioItemRequest(string? Caption = null, long? Views = null);

/// <summary>Работа из своей завершённой сделки. <c>caption</c> — комментарий, необязательно.</summary>
public sealed record AddDealToPortfolioRequest(Guid OrderId, string? Caption = null);

/// <summary>
/// Сколько мест в дне уже занято оплаченными заказами по площадке и формату (ADR 0023). Свободно = <c>dailyLimit</c> цены
/// минус <c>taken</c>, если день отмечен свободным. Дни без занятых мест не перечисляются.
/// </summary>
public sealed record BookedSlotsDto(Guid ChannelId, AdFormatCode Format, DateOnly Day, int Taken);

// ───────── Компания ─────────

/// <summary>Анкета компании. <c>phone</c> — телефон для связи (+998 и 9 цифр): нужен, чтобы отправлять заявки блогерам.</summary>
public sealed record SaveCompanyProfileRequest(
    string Name,
    string Industry,
    string? Website,
    string? City,
    string? About,
    MoneyDto? TypicalBudget,
    uint? Version = null,
    string? Phone = null);

public sealed record CompanyProfileResponse(
    Guid Id,
    string Name,
    string Industry,
    string? Website,
    string? City,
    string? About,
    MoneyDto? TypicalBudget,
    uint Version,
    string? LogoUrl = null,
    string? LegalName = null,
    string? Tin = null,
    string? Phone = null);

/// <summary>
/// Страница компании для блогеров (ADR 0035): чем занимается, сколько заказов завершила и что о ней пишут блогеры.
/// Телефона и реквизитов здесь нет: телефон блогер видит только в заявке, реквизиты — никогда.
/// <c>onPlatformSince</c> — когда компания заполнила профиль; <c>latestReviews</c> — три последних отзыва блогеров.
/// </summary>
public sealed record PublicCompanyProfileResponse(
    Guid Id,
    string Name,
    string Industry,
    string? Website,
    string? City,
    string? About,
    MoneyDto? TypicalBudget,
    string? LogoUrl,
    DateTime OnPlatformSince,
    Reviews.TrustResponse Trust,
    IReadOnlyList<Reviews.ReviewResponse> LatestReviews);

/// <summary>
/// Реквизиты компании для закрывающих документов: юридическое название и ИНН (9 цифр).
/// Пустые значения — стереть. Сохраняются отдельно от анкеты: меняются реже и проверяются строже.
/// </summary>
public sealed record SaveCompanyRequisitesRequest(string? LegalName, string? Tin);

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

// ───────── Проверка статистики по скриншотам ─────────

[JsonConverter(typeof(CamelCaseEnumConverter<StatsReviewState>))]
public enum StatsReviewState
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
}

/// <summary>
/// Заявка на проверку охватов: цифры, которые надо подтвердить, и 1–10 проверенных файлов
/// (<c>purpose = statsProof</c>): скриншоты или запись экрана статистики площадки.
/// </summary>
public sealed record SubmitStatsReviewRequest(
    long Subscribers,
    long? AverageViews,
    int? StatsPeriodDays,
    int? StatsPostsCount,
    IReadOnlyList<Guid> FileIds,
    string? Note,
    AudienceDto? Audience = null);

/// <summary>Заявка глазами блогера: что заявлено, что приложено и чем кончилось.</summary>
public sealed record StatsReviewResponse(
    Guid Id,
    Guid ChannelId,
    StatsReviewState Status,
    long Subscribers,
    long? AverageViews,
    int? StatsPeriodDays,
    int? StatsPostsCount,
    string? Note,
    IReadOnlyList<Files.AttachmentResponse> Files,
    DateTime CreatedAt,
    DateTime? ReviewedAt,
    string? RejectReason,
    AudienceDto? Audience = null);

/// <summary>Заявка в очереди модератора: кто, какая площадка, что сейчас в профиле и что просят подтвердить.</summary>
public sealed record PendingStatsReviewResponse(
    Guid Id,
    Guid ChannelId,
    Guid ProfileId,
    string DisplayName,
    PlatformCode Platform,
    string Handle,
    string Url,
    ChannelStatsResponse Current,
    StatsReviewResponse Review);

/// <summary>Подтвердить цифры, которые видны на скриншотах. Можно поправить заявленные.</summary>
public sealed record ApproveStatsReviewRequest(long Subscribers, long? AverageViews, int? StatsPeriodDays, int? StatsPostsCount);

public sealed record RejectStatsReviewRequest(string Reason);
