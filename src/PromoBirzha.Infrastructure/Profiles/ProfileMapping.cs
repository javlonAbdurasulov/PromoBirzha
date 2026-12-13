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

    public static IReadOnlyList<PriceResponse> ToPrices(this BloggerChannel channel) => channel.Prices
        .OrderBy(p => p.Format)
        .Select(p => new PriceResponse(p.Format.ToCode(), MoneyDto.From(p.Price), p.PinHours, p.KeepDays, p.Note, p.Cash is { } cash ? MoneyDto.From(cash) : null, MoneyDto.From(Money.Create(p.OnlineMinor, p.Price.Currency)), p.DailyLimit))
        .ToList();

    /// <summary>Адрес фото или обложки в API; null — не загружено.</summary>
    public static string? MediaUrl(Guid? fileId) => fileId is { } id ? FileUrls.Content(id) : null;

    public static OwnChannelResponse ToOwn(this BloggerChannel channel, MarketOptions market, StatsReviewResponse? latestReview = null) => new(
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
        channel.ToPrices(),
        latestReview);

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
        profile.Channels.OrderBy(c => c.CreatedAt).Select(c => c.ToOwn(market, reviews?.GetValueOrDefault(c.Id))).ToList(),
        profile.Availability.Where(a => a.To >= today).OrderBy(a => a.From).Select(a => new DateRangeDto(a.From, a.To)).ToList(),
        profile.Version,
        MediaUrl(profile.AvatarFileId),
        MediaUrl(profile.CoverFileId),
        profile.MainChannel?.Id,
        profile.PrimaryChannelId is not null,
        profile.Phone);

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
                market.AdsAllowed(c.Platform) ? c.ToPrices() : [],
                c.Id))
            .ToList(),
        profile.Availability
            .Where(a => a.To >= today && a.From <= today.AddDays(90))
            .OrderBy(a => a.From)
            .Select(a => new DateRangeDto(a.From < today ? today : a.From, a.To))
            .ToList(),
        trust,
        latestReviews,
        MediaUrl(profile.AvatarFileId),
        MediaUrl(profile.CoverFileId),
        profile.MainChannel?.Id,
        booked ?? []);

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
