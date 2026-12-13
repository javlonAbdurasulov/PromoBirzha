using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Catalog;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Stats;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Catalog;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.Infrastructure.Profiles;
using PromoBirzha.Infrastructure.Reviews;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Stats;

internal sealed class StatsService(
    AppDbContext db,
    StatsSnapshotStore snapshots,
    StatsCounters counters,
    IOptions<MarketOptions> market,
    IOptions<StatsOptions> options,
    TimeProvider time) : IStatsService
{
    /// <summary>Подсказку цены округляем до 1 000 сум: точнее она всё равно не бывает. В минимальных единицах UZS.</summary>
    private const long PriceStepMinor = 1_000 * 100;

    /// <summary>Подсказку цены показываем, только если похожих блогеров не меньше стольких.</summary>
    private const int PriceHintMinBloggers = 5;

    private MarketOptions Market => market.Value;

    private DateOnly Today => ProfileValidation.Today(Market.DefaultTimeZone, time.GetUtcNow());

    public async Task<HomeStatsResponse> GetHomeAsync(CancellationToken cancellationToken) =>
        (await snapshots.GetAsync(cancellationToken)).Home;

    public async Task<IReadOnlyList<BadgeCode>> PublicBadgesAsync(Guid profileId, CancellationToken cancellationToken) =>
        (await snapshots.GetAsync(cancellationToken)).PublicBadges(profileId);

    public async Task<CatalogPageResponse> WithBadgesAsync(CatalogPageResponse page, CancellationToken cancellationToken)
    {
        if (page.Items.Count == 0)
        {
            return page;
        }

        var snapshot = await snapshots.GetAsync(cancellationToken);
        return page with { Items = page.Items.Select(item => item with { Badges = snapshot.PublicBadges(item.ProfileId) }).ToList() };
    }

    public async Task<Result> RecordProfileViewAsync(Guid profileId, Guid? viewerUserId, string visitor, CancellationToken cancellationToken)
    {
        var owner = await db.BloggerProfiles
            .Where(p => p.Id == profileId)
            .Select(p => (Guid?)p.UserId)
            .FirstOrDefaultAsync(cancellationToken);
        if (owner is null)
        {
            return Result.Failure(ProfileErrors.ProfileNotFound);
        }

        // Свой профиль блогер не накручивает: просмотр принимаем, но не считаем.
        if (viewerUserId != owner)
        {
            await counters.RecordVisitAsync(profileId, Today, viewerUserId?.ToString("N") ?? visitor, cancellationToken);
        }

        return Result.Success();
    }

    public async Task RecordCatalogShownAsync(CatalogPageResponse page, string? topic, CancellationToken cancellationToken)
    {
        var today = Today;
        await counters.RecordShownAsync(page.Items.Select(item => item.ProfileId).ToList(), today, cancellationToken);

        // Тематику считаем один раз на поиск — по первой странице, а не при каждом листании.
        if (page.Page == 1 && ParseTopic(topic) is { } chosen)
        {
            await counters.RecordTopicAsync(chosen.ToString(), today, cancellationToken);
        }
    }

    public async Task<Result<BloggerInsightsResponse>> GetInsightsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var profile = await db.BloggerProfiles
            .AsNoTracking()
            .Include(p => p.Channels).ThenInclude(c => c.Prices)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        if (profile is null)
        {
            return Result.Failure<BloggerInsightsResponse>(ProfileErrors.ProfileNotFound);
        }

        var today = Today;
        var now = time.GetUtcNow();
        var period = options.Value.PeriodDays;
        var interest = await counters.ProfileAsync(profile.Id, today, period, cancellationToken);

        var facts = await FactsAsync(profile, now, cancellationToken);
        var channels = profile.Channels
            .Where(c => Market.AdsAllowed(c.Platform) && c.Prices.Any(p => p.CurrencyCode == Market.Currency))
            .ToList();

        return Result.Success(new BloggerInsightsResponse(
            period,
            interest is not null,
            interest?.Visitors ?? 0,
            interest?.Shown ?? 0,
            await PlaceAsync(profile, channels, today, cancellationToken),
            StatsRules.Badges(facts),
            StatsRules.Level(facts),
            await PriceHintsAsync(profile.Id, channels, cancellationToken)));
    }

    private async Task<BloggerFacts> FactsAsync(BloggerProfile profile, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var trust = await TrustQueries.ForBloggerAsync(db, profile.Id, cancellationToken);

        var disputes = (await db.ReadRowsAsync(
            StatsSql.Deals(oneBlogger: true),
            StatsSql.Parameters(("profile", profile.Id), ("disputesSince", now.AddDays(-StatsRules.DisputeWindowDays)), ("minDeals", 0)),
            reader => reader.Int("Disputes"),
            cancellationToken)).SingleOrDefault();

        var response = (await db.ReadRowsAsync(
            StatsSql.Responses(oneBlogger: true),
            StatsSql.Parameters(("profile", profile.Id), ("since", now.AddDays(-StatsRules.ResponseWindowDays)), ("dayTaken", StatsSql.DayTaken)),
            reader => (Answered: reader.Int("Answered"), Median: reader.DoubleOrNull("MedianMinutes")),
            cancellationToken)).SingleOrDefault();

        return new BloggerFacts(
            trust.CompletedDeals,
            disputes,
            trust.Rating,
            trust.Reviews,
            response.Answered,
            response.Median,
            profile.Channels.Any(c => c.OwnershipStatus == OwnershipStatus.Verified));
    }

    /// <summary>Место на основной площадке и первом формате её прайса — в порядке «Сначала проверенные», как у заказчика по умолчанию.</summary>
    private async Task<SearchPlaceResponse?> PlaceAsync(BloggerProfile profile, List<BloggerChannel> channels, DateOnly today, CancellationToken cancellationToken)
    {
        var main = channels.FirstOrDefault(c => c.Id == profile.PrimaryChannelId)
            ?? channels.OrderByDescending(c => c.Subscribers).ThenBy(c => c.Id).FirstOrDefault();
        if (main is null)
        {
            return null;
        }

        var format = main.Prices.Where(p => p.CurrencyCode == Market.Currency).Min(p => p.Format);
        var everyone = await RankAsync(Filter(main.Platform, format, topic: null), profile.Id, today, cancellationToken);
        if (everyone is null)
        {
            return null;
        }

        var topic = profile.Topics.Length > 0 ? profile.Topics[0] : (BloggerTopic?)null;
        var inTopic = topic is { } chosen ? await RankAsync(Filter(main.Platform, format, chosen), profile.Id, today, cancellationToken) : null;

        return new SearchPlaceResponse(
            main.Platform.ToCode(),
            format.ToCode(),
            everyone.Value.Place,
            everyone.Value.Total,
            topic?.ToCode(),
            inTopic?.Place,
            inTopic?.Total);
    }

    private async Task<(int Place, int Total)?> RankAsync(CatalogFilter filter, Guid profileId, DateOnly today, CancellationToken cancellationToken)
    {
        var (sql, parameters) = CatalogSql.Place(filter, Market.Currency, today, profileId);
        var rows = await db.ReadRowsAsync(sql, parameters, reader => (Place: reader.Int("Place"), Total: reader.Int("Total")), cancellationToken);
        return rows.Count == 0 ? null : rows[0];
    }

    private static CatalogFilter Filter(Platform platform, AdFormat format, BloggerTopic? topic) => new(
        Platform: platform,
        Format: format,
        Search: null,
        Topic: topic,
        City: null,
        MinViews: null,
        MinSubscribers: null,
        MaxPriceMinor: null,
        FreeFrom: null,
        FreeTo: null,
        VerifiedOnly: false,
        Sort: CatalogSort.Recommended,
        Page: 1,
        PageSize: CatalogFilter.DefaultPageSize);

    private async Task<IReadOnlyList<PriceHintResponse>> PriceHintsAsync(Guid profileId, List<BloggerChannel> channels, CancellationToken cancellationToken)
    {
        var hints = new List<PriceHintResponse>();
        foreach (var channel in channels.Where(c => c.Subscribers > 0))
        {
            var from = Math.Max(1, channel.Subscribers / 2);
            var to = channel.Subscribers * 2;
            foreach (var price in channel.Prices.Where(p => p.CurrencyCode == Market.Currency).OrderBy(p => p.Format))
            {
                var row = (await db.ReadRowsAsync(
                    StatsSql.PriceHint,
                    StatsSql.Parameters(
                        ("platform", channel.Platform.ToString()),
                        ("format", price.Format.ToString()),
                        ("currency", Market.Currency),
                        ("profile", profileId),
                        ("subscribersFrom", from),
                        ("subscribersTo", to)),
                    reader => (Bloggers: reader.Int("Bloggers"), Low: reader.DoubleOrNull("Low"), High: reader.DoubleOrNull("High")),
                    cancellationToken)).Single();

                if (row.Bloggers < PriceHintMinBloggers || row.Low is not { } low || row.High is not { } high)
                {
                    continue;
                }

                var currency = Market.GetCurrency();
                hints.Add(new PriceHintResponse(
                    channel.Id,
                    price.Format.ToCode(),
                    MoneyDto.From(Money.Create(Round(low), currency)),
                    MoneyDto.From(Money.Create(Math.Max(Round(low), Round(high)), currency)),
                    row.Bloggers,
                    from,
                    to));
            }
        }

        return hints;
    }

    private static long Round(double minor) => Math.Max(PriceStepMinor, (long)Math.Round(minor / PriceStepMinor) * PriceStepMinor);

    /// <summary>Код тематики из адреса каталога (realEstate, food). Числа и незнакомые слова — не тематика.</summary>
    private static BloggerTopic? ParseTopic(string? topic) =>
        !string.IsNullOrWhiteSpace(topic) && char.IsAsciiLetter(topic[0])
            && Enum.TryParse<BloggerTopic>(topic, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : null;
}
