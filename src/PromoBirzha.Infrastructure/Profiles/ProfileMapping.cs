using PromoBirzha.Application.Common;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Domain.Profiles;

namespace PromoBirzha.Infrastructure.Profiles;

/// <summary>Сущности → DTO. Отдельно от сущностей: в ответ уходят только перечисленные поля.</summary>
internal static class ProfileMapping
{
    public static PlatformCode ToCode(this Platform platform) => (PlatformCode)(int)platform;

    public static Platform ToDomain(this PlatformCode code) => (Platform)(int)code;

    public static AdFormatCode ToCode(this AdFormat format) => (AdFormatCode)(int)format;

    public static AdFormat ToDomain(this AdFormatCode code) => (AdFormat)(int)code;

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
        .Select(p => new PriceResponse(p.Format.ToCode(), MoneyDto.From(p.Price), p.PinHours, p.KeepDays, p.Note))
        .ToList();

    public static OwnChannelResponse ToOwn(this BloggerChannel channel, MarketOptions market) => new(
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
        channel.ToPrices());

    public static OwnBloggerProfileResponse ToOwn(this BloggerProfile profile, MarketOptions market, DateOnly today) => new(
        profile.Id,
        profile.DisplayName,
        profile.Niche,
        profile.City,
        profile.About,
        profile.TimeZone,
        profile.HasVerifiedChannel,
        profile.Channels.OrderBy(c => c.CreatedAt).Select(c => c.ToOwn(market)).ToList(),
        profile.Availability.Where(a => a.To >= today).OrderBy(a => a.From).Select(a => new DateRangeDto(a.From, a.To)).ToList(),
        profile.Version);

    /// <summary>Для заказчика: без кода проверки и причин отказа, без цен на запрещённых площадках.</summary>
    public static PublicBloggerProfileResponse ToPublic(
        this BloggerProfile profile,
        MarketOptions market,
        DateOnly today,
        Application.Reviews.TrustResponse trust,
        IReadOnlyList<Application.Reviews.ReviewResponse> latestReviews) => new(
        profile.Id,
        profile.DisplayName,
        profile.Niche,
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
        latestReviews);

    public static CompanyProfileResponse ToResponse(this CompanyProfile profile) => new(
        profile.Id,
        profile.Name,
        profile.Industry,
        profile.Website,
        profile.City,
        profile.About,
        profile.TypicalBudget is { } budget ? MoneyDto.From(budget) : null,
        profile.Version);
}
