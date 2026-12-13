using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Stats;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.Infrastructure.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Stats;

/// <summary>Считает снимок статистики из заказов, профилей и счётчиков тематик. Несколько запросов на всю площадку — раз в час.</summary>
internal sealed class StatsCalculator(AppDbContext db, StatsCounters counters, IOptions<MarketOptions> market, TimeProvider time)
{
    public const int LeadersPeriodDays = 30;
    public const int NewcomersPeriodDays = 30;
    public const int PopularPeriodDays = 7;

    private const int ShownLeaders = 4;
    private const int ShownTopicLeaders = 3;
    private const int ShownFast = 4;
    private const int ShownNewcomers = 4;
    private const int ShownTopics = 6;

    /// <summary>Сколько лидеров брать из базы: из них же раскладываются лидеры по тематикам.</summary>
    private const int LeaderCandidates = 300;

    private MarketOptions Market => market.Value;

    public async Task<StatsSnapshot> CalculateAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var today = ProfileValidation.Today(Market.DefaultTimeZone, now);
        var currency = Market.Currency;

        var site = (await db.ReadRowsAsync(
            StatsSql.Counters,
            StatsSql.Parameters(("currency", currency)),
            reader => new SiteCountersResponse(
                reader.Int("Bloggers"),
                reader.Int("Deals"),
                MoneyDto.From(Money.Create(reader.Long("Online"), Market.GetCurrency()))),
            cancellationToken)).Single();

        var leaders = await db.ReadRowsAsync(
            StatsSql.Leaders,
            StatsSql.Parameters(("since", now.AddDays(-LeadersPeriodDays)), ("limit", LeaderCandidates)),
            reader => (ProfileId: reader.Id("ProfileId"), Deals: reader.Int("Deals")),
            cancellationToken);

        var responses = await db.ReadRowsAsync(
            StatsSql.Responses(oneBlogger: false),
            StatsSql.Parameters(("since", now.AddDays(-StatsRules.ResponseWindowDays)), ("dayTaken", StatsSql.DayTaken)),
            reader => (ProfileId: reader.Id("ProfileId"), Answered: reader.Int("Answered"), Median: reader.DoubleOrNull("MedianMinutes")),
            cancellationToken);

        var deals = await db.ReadRowsAsync(
            StatsSql.Deals(oneBlogger: false),
            StatsSql.Parameters(("disputesSince", now.AddDays(-StatsRules.DisputeWindowDays)), ("minDeals", StatsRules.ReliableDeals)),
            reader => (ProfileId: reader.Id("ProfileId"), Completed: reader.Int("Completed"), Disputes: reader.Int("Disputes")),
            cancellationToken);

        var newcomers = await db.ReadRowsAsync(
            StatsSql.Newcomers,
            StatsSql.Parameters(("since", now.AddDays(-NewcomersPeriodDays)), ("currency", currency), ("limit", ShownNewcomers * 2)),
            reader => (ProfileId: reader.Id("ProfileId"), CreatedAt: reader.GetFieldValue<DateTimeOffset>(reader.GetOrdinal("CreatedAt"))),
            cancellationToken);

        var reliable = deals.Where(row => StatsRules.IsReliable(row.Completed, row.Disputes)).Select(row => row.ProfileId).ToHashSet();
        var fast = responses
            .Where(row => StatsRules.IsFastResponder(row.Answered, row.Median))
            .OrderBy(row => row.Median)
            .ThenByDescending(row => row.Answered)
            .ThenBy(row => row.ProfileId)
            .ToList();

        var ids = leaders.Select(row => row.ProfileId)
            .Concat(fast.Take(ShownFast * 2).Select(row => row.ProfileId))
            .Concat(newcomers.Select(row => row.ProfileId))
            .Distinct()
            .ToList();
        var profiles = await LoadAsync(ids, cancellationToken);

        var shownLeaders = leaders
            .Where(row => profiles.ContainsKey(row.ProfileId))
            .Select(row => (Profile: profiles[row.ProfileId], Leader: new LeaderResponse(profiles[row.ProfileId].Highlight, row.Deals)))
            .ToList();

        // По тематикам: тематики с большим числом сделок у лидеров — первыми.
        var topicLeaders = Enum.GetValues<BloggerTopic>()
            .Select(topic => (Topic: topic, Leaders: shownLeaders.Where(row => row.Profile.Topics.Contains(topic)).Select(row => row.Leader).ToList()))
            .Where(group => group.Leaders.Count > 0)
            .OrderByDescending(group => group.Leaders.Sum(leader => leader.Deals))
            .ThenBy(group => group.Topic)
            .Select(group => new TopicLeadersResponse(group.Topic.ToCode(), group.Leaders.Take(ShownTopicLeaders).ToList()))
            .ToList();

        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(Market.DefaultTimeZone, out var found) ? found : TimeZoneInfo.Utc;
        var popular = (await counters.TopicsAsync(today, PopularPeriodDays, cancellationToken))
            .Select(pair => (Known: Enum.TryParse<BloggerTopic>(pair.Key, out var topic) && Enum.IsDefined(topic), Topic: topic, Count: pair.Value))
            .Where(row => row.Known && row.Count > 0)
            .OrderByDescending(row => row.Count)
            .ThenBy(row => row.Topic)
            .Take(ShownTopics)
            .Select(row => new PopularTopicResponse(row.Topic.ToCode(), row.Count))
            .ToList();

        var home = new HomeStatsResponse(
            now,
            site,
            LeadersPeriodDays,
            shownLeaders.Take(ShownLeaders).Select(row => row.Leader).ToList(),
            topicLeaders,
            StatsRules.ResponseWindowDays,
            fast.Where(row => profiles.ContainsKey(row.ProfileId))
                .Take(ShownFast)
                .Select(row => new FastResponderResponse(profiles[row.ProfileId].Highlight, (int)Math.Round(row.Median ?? 0), row.Answered))
                .ToList(),
            NewcomersPeriodDays,
            newcomers.Where(row => profiles.ContainsKey(row.ProfileId))
                .Take(ShownNewcomers)
                .Select(row => new NewcomerResponse(
                    profiles[row.ProfileId].Highlight,
                    DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(row.CreatedAt, zone).DateTime)))
                .ToList(),
            PopularPeriodDays,
            popular);

        return new StatsSnapshot(now, home, reliable, fast.Select(row => row.ProfileId).ToHashSet());
    }

    private sealed record Loaded(BloggerHighlightResponse Highlight, IReadOnlyCollection<BloggerTopic> Topics);

    /// <summary>Профили для подборок: основной аккаунт на разрешённой площадке. Удалённые аккаунты и блогеры без площадок — мимо.</summary>
    private async Task<Dictionary<Guid, Loaded>> LoadAsync(List<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, Loaded>();
        }

        var profiles = await db.BloggerProfiles
            .AsNoTracking()
            .Include(p => p.Channels)
            .Where(p => ids.Contains(p.Id) && !db.Users.Any(u => u.Id == p.UserId && u.DeletedAt != null))
            .ToListAsync(cancellationToken);

        var result = new Dictionary<Guid, Loaded>();
        foreach (var profile in profiles)
        {
            var allowed = profile.Channels.Where(c => Market.AdsAllowed(c.Platform)).ToList();
            var main = allowed.FirstOrDefault(c => c.Id == profile.PrimaryChannelId)
                ?? allowed.OrderByDescending(c => c.Subscribers).ThenBy(c => c.Id).FirstOrDefault();
            if (main is null)
            {
                continue;
            }

            result[profile.Id] = new Loaded(
                new BloggerHighlightResponse(
                    profile.Id,
                    main.Handle,
                    main.Platform.ToCode(),
                    main.Subscribers,
                    profile.Topics.ToCodes(),
                    profile.City,
                    ProfileMapping.MediaUrl(profile.AvatarFileId)),
                profile.Topics);
        }

        return result;
    }
}
