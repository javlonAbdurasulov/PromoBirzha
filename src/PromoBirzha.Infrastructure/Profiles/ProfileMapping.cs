using PromoBirzha.Application.Common;
using PromoBirzha.Application.Files;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Profiles;

/// <summary>Сущности → DTO. Отдельно от сущностей: в ответ уходят только перечисленные поля.</summary>
internal static class ProfileMapping
{
    public static PlatformCode ToCode(this Platform platform) => (PlatformCode)(int)platform;

    public static Platform ToDomain(this PlatformCode code) => (Platform)(int)code;

    public static AdFormatCode ToCode(this AdFormat format) => (AdFormatCode)(int)format;

    public static AdFormat ToDomain(this AdFormatCode code) => (AdFormat)(int)code;

    public static TopicCode ToCode(this BloggerTopic topic) => (TopicCode)(int)topic;

    public static IReadOnlyList<ContentLanguageCode> ToCodes(this IEnumerable<ContentLanguage> languages) =>
        languages.Select(l => (ContentLanguageCode)(int)l).ToList();

    /// <summary>Блоки «О себе» (ADR 0029). Все пустые — null, чтобы фронт не рисовал пустой раздел.</summary>
    public static ProfileStoryDto? ToStory(this BloggerProfile profile) =>
        profile.Audience is null && profile.Brands is null && profile.NotAdvertising is null && profile.WorkStyle is null
            ? null
            : new ProfileStoryDto(profile.Audience, profile.Brands, profile.NotAdvertising, profile.WorkStyle);

    /// <summary>Аудитория аккаунта с уровнем доверия (ADR 0030); null — блогер не указал.</summary>
    public static ChannelAudienceResponse? ToAudience(this BloggerChannel channel) =>
        channel.Audience is { } audience
            ? new ChannelAudienceResponse(
                audience.ToDto(),
                (StatsLevel)(int)channel.AudienceVerification,
                (channel.AudienceUpdatedAt ?? channel.StatsUpdatedAt).UtcDateTime)
            : null;

    public static AudienceDto ToDto(this ChannelAudience audience) => new(
        audience.FemalePercent,
        audience.Ages.ToList(),
        audience.Cities.Select(c => new AudienceCityDto(c.Name, c.Percent)).ToList(),
        audience.LanguageShares.Select(l => new AudienceLanguageDto((AudienceLanguageCode)(int)l.Language, l.Percent)).ToList(),
        audience.Ages.Count == 0 ? [] : audience.AgeGroupLabels.ToList());

    /// <summary>Аудитория из запроса — по правилам площадки: у Telegram языки, у остальных пол, возраст и города.</summary>
    public static Result<ChannelAudience> ToDomain(this AudienceDto dto, Platform platform) => ChannelAudience.Create(
        platform,
        dto.FemalePercent,
        dto.Ages,
        dto.Cities?.Select(c => new AudienceCity(c.Name, c.Percent)).ToList(),
        dto.Languages?.Select(l => new AudienceLanguageShare((AudienceLanguage)(int)l.Language, l.Percent)).ToList());

    public static PortfolioItemResponse ToResponse(this PortfolioItem item) => new(
        item.Id,
        item.Url,
        item.Platform.ToCode(),
        item.Caption,
        item.Views,
        MediaUrl(item.CoverFileId),
        item.FromDeal,
        item.DealOn);

    public static BloggerTopic ToDomain(this TopicCode code) => (BloggerTopic)(int)code;

    public static IReadOnlyList<TopicCode> ToCodes(this IEnumerable<BloggerTopic> topics) => topics.Select(t => t.ToCode()).ToList();

    public static bool IsDefinedPlatform(PlatformCode code) => Enum.IsDefined(code);

    public static bool IsDefinedFormat(AdFormatCode code) => Enum.IsDefined(code);

    public static ChannelStatsResponse ToStats(this BloggerChannel channel) => new(
        channel.Subscribers,
        channel.AverageViews,
        channel.StatsPeriodDays,
        channel.StatsPostsCount,
        channel.StatsUpdatedAt.UtcDateTime,
        (StatsLevel)(int)channel.StatsVerification);

    /// <summary>Цены площадки; <paramref name="dayLimits"/> — особые дни профиля (только с сегодняшнего), раскладываются по форматам.</summary>
    public static IReadOnlyList<PriceResponse> ToPrices(this BloggerChannel channel, IEnumerable<DayLimit>? dayLimits = null)
    {
        var special = (dayLimits ?? []).Where(l => l.ChannelId == channel.Id).ToList();
        return channel.Prices
            .OrderBy(p => p.Format)
            .Select(p => new PriceResponse(
                p.Format.ToCode(),
                MoneyDto.From(p.Price),
                p.PinHours,
                p.KeepDays,
                p.Note,
                p.Cash is { } cash ? MoneyDto.From(cash) : null,
                MoneyDto.From(Money.Create(p.OnlineMinor, p.Price.Currency)),
                p.DailyLimit,
                p.ExampleUrl,
                special.Where(l => l.Format == p.Format).OrderBy(l => l.Day).Select(l => new DayLimitDto(l.Day, l.Limit)).ToList()))
            .ToList();
    }

    /// <summary>Особые дни профиля с сегодняшнего: прошедшие не показываем.</summary>
    public static IEnumerable<DayLimit> UpcomingDayLimits(this BloggerProfile profile, DateOnly today) =>
        profile.DayLimits.Where(l => l.Day >= today);

    /// <summary>Заказчику — свободные даты на 90 дней вперёд, с сегодняшнего дня.</summary>
    private static List<DateRangeDto> ToPublicWindow(this IEnumerable<AvailabilityInterval> intervals, DateOnly today) =>
        intervals.Select(a => new DateRangeDto(a.From, a.To)).ToList().ToPublicWindow(today);

    private static List<DateRangeDto> ToPublicWindow(this List<DateRangeDto> ranges, DateOnly today) =>
        ranges
            .Where(r => r.To >= today && r.From <= today.AddDays(PublicAvailabilityDays))
            .Select(r => new DateRangeDto(r.From < today ? today : r.From, r.To))
            .ToList();

    /// <summary>На сколько дней вперёд заказчик видит свободные даты.</summary>
    public const int PublicAvailabilityDays = 90;

    /// <summary>Адрес фото или обложки в API; null — не загружено.</summary>
    public static string? MediaUrl(Guid? fileId) => fileId is { } id ? FileUrls.Content(id) : null;

    public static OwnChannelResponse ToOwn(
        this BloggerChannel channel,
        MarketOptions market,
        StatsReviewResponse? latestReview = null,
        IEnumerable<DayLimit>? dayLimits = null,
        IEnumerable<AvailabilityInterval>? availability = null) => new(
        channel.Id,
        channel.Platform.ToCode(),
        channel.Handle,
        channel.Url,
        channel.ToStats(),
        new OwnershipResponse(
            (OwnershipState)(int)channel.OwnershipStatus,
            channel.OwnershipCode,
            channel.OwnershipRequestedAt?.UtcDateTime,
            channel.OwnershipRejectReason),
        market.AdsAllowed(channel.Platform),
        channel.ToPrices(dayLimits),
        latestReview,
        channel.ToAudience(),
        (availability ?? []).Select(a => new DateRangeDto(a.From, a.To)).ToList());

    /// <summary>Свой профиль вместе с последней заявкой на проверку статистики по каждой площадке.</summary>
    public static async Task<OwnBloggerProfileResponse> ToOwnAsync(
        this BloggerProfile profile,
        AppDbContext db,
        MarketOptions market,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var reviews = await StatsReviewService.LatestByChannelAsync(db, profile.Channels.Select(c => c.Id).ToList(), cancellationToken);
        return profile.ToOwn(market, today, reviews);
    }

    public static OwnBloggerProfileResponse ToOwn(
        this BloggerProfile profile,
        MarketOptions market,
        DateOnly today,
        IReadOnlyDictionary<Guid, StatsReviewResponse>? reviews = null) => new(
        profile.Id,
        profile.DisplayName,
        profile.Niche,
        profile.Topics.ToCodes(),
        profile.City,
        profile.About,
        profile.HasVerifiedChannel,
        profile.Channels
            .OrderBy(c => c.CreatedAt)
            .Select(c => c.ToOwn(market, reviews?.GetValueOrDefault(c.Id), profile.UpcomingDayLimits(today), profile.UpcomingAvailability(c.Id, today)))
            .ToList(),
        profile.UpcomingAvailabilityOfAnyChannel(today).Select(r => new DateRangeDto(r.From, r.To)).ToList(),
        profile.Version,
        MediaUrl(profile.AvatarFileId),
        MediaUrl(profile.CoverFileId),
        profile.MainChannel?.Id,
        profile.PrimaryChannelId is not null,
        profile.Phone,
        profile.Languages.ToCodes(),
        profile.ToStory(),
        profile.GalleryFileIds.Select(id => new GalleryImageDto(id, FileUrls.Content(id))).ToList(),
        MediaUrl(profile.IntroVideoFileId));

    /// <summary>Для заказчика: без кода проверки и причин отказа, без цен на запрещённых площадках.</summary>
    public static PublicBloggerProfileResponse ToPublic(
        this BloggerProfile profile,
        MarketOptions market,
        DateOnly today,
        Application.Reviews.TrustResponse trust,
        IReadOnlyList<Application.Reviews.ReviewResponse> latestReviews,
        IReadOnlyList<BookedSlotsDto>? booked = null) => new(
        profile.Id,
        profile.DisplayName,
        profile.Niche,
        profile.Topics.ToCodes(),
        profile.City,
        profile.About,
        profile.HasVerifiedChannel,
        profile.Channels
            .OrderByDescending(c => c.IsOwnershipVerified)
            .ThenByDescending(c => c.Subscribers)
            .Select(c => new PublicChannelResponse(
                c.Platform.ToCode(),
                c.Handle,
                c.Url,
                c.ToStats(),
                c.IsOwnershipVerified,
                market.AdsAllowed(c.Platform) ? c.ToPrices(profile.UpcomingDayLimits(today)) : [],
                c.Id,
                c.ToAudience(),
                profile.UpcomingAvailability(c.Id, today).ToPublicWindow(today)))
            .ToList(),
        profile.UpcomingAvailabilityOfAnyChannel(today).Select(r => new DateRangeDto(r.From, r.To)).ToList().ToPublicWindow(today),
        trust,
        latestReviews,
        MediaUrl(profile.AvatarFileId),
        MediaUrl(profile.CoverFileId),
        profile.MainChannel?.Id,
        booked ?? [],
        Badges: null,
        Languages: profile.Languages.ToCodes(),
        Story: profile.ToStory(),
        Gallery: profile.GalleryFileIds.Select(FileUrls.Content).ToList(),
        IntroVideoUrl: MediaUrl(profile.IntroVideoFileId));

    /// <summary>Что о компании видят блогеры: без телефона, юридического названия и ИНН.</summary>
    public static PublicCompanyProfileResponse ToPublic(this CompanyProfile profile, Application.Reviews.TrustResponse trust, IReadOnlyList<Application.Reviews.ReviewResponse> latestReviews) => new(
        profile.Id,
        profile.Name,
        profile.Industry,
        profile.Website,
        profile.City,
        profile.About,
        profile.TypicalBudget is { } budget ? MoneyDto.From(budget) : null,
        MediaUrl(profile.LogoFileId),
        profile.CreatedAt.UtcDateTime,
        trust,
        latestReviews);

    public static CompanyProfileResponse ToResponse(this CompanyProfile profile) => new(
        profile.Id,
        profile.Name,
        profile.Industry,
        profile.Website,
        profile.City,
        profile.About,
        profile.TypicalBudget is { } budget ? MoneyDto.From(budget) : null,
        profile.Version,
        MediaUrl(profile.LogoFileId),
        profile.LegalName,
        profile.Tin,
        profile.Phone);
}
