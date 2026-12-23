using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using PromoBirzha.Application.Catalog;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Application.Saved;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.Infrastructure.Profiles;
using PromoBirzha.Infrastructure.Reviews;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Saved;

internal sealed class MyBloggersService(AppDbContext db, IOptions<MarketOptions> market, TimeProvider time) : IMyBloggersService
{
    /// <summary>Сколько блогеров из прошлых заказов показываем: последних. Избранных — не больше SavedBlogger.MaxPerUser.</summary>
    private const int WorkedShown = 200;

    public async Task<IReadOnlyList<MyBloggerResponse>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        var saved = await db.SavedBloggers.AsNoTracking()
            .Where(s => s.UserId == userId)
            .ToDictionaryAsync(s => s.BloggerProfileId, s => s.CreatedAt, cancellationToken);

        var worked = await db.Orders.AsNoTracking()
            .Where(o => o.CompanyUserId == userId && o.Status == OrderStatus.Completed)
            .GroupBy(o => o.BloggerProfileId)
            .Select(g => new { ProfileId = g.Key, Deals = g.Count(), LastAt = g.Max(o => o.CreatedAt) })
            .OrderByDescending(x => x.LastAt)
            .Take(WorkedShown)
            .ToDictionaryAsync(x => x.ProfileId, cancellationToken);
        var workedIds = worked.Keys.ToList();
        var lastOrders = (await db.Orders.AsNoTracking()
                .Where(o => o.CompanyUserId == userId && o.Status == OrderStatus.Completed && workedIds.Contains(o.BloggerProfileId))
                .GroupBy(o => o.BloggerProfileId)
                .Select(g => g.OrderByDescending(o => o.CreatedAt).Select(o => new { o.BloggerProfileId, o.Id, o.PublishOn }).First())
                .ToListAsync(cancellationToken))
            .ToDictionary(o => o.BloggerProfileId);

        var ids = saved.Keys.Union(workedIds).ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var profiles = await db.BloggerProfiles.AsNoTracking()
            .Include(p => p.Channels).ThenInclude(c => c.Prices)
            .Include(p => p.Availability)
            .AsSplitQuery()
            .Where(p => ids.Contains(p.Id) && !db.Users.Any(u => u.Id == p.UserId && u.DeletedAt != null))
            .ToListAsync(cancellationToken);
        var trust = await TrustQueries.ForManyAsync(db, ids, OrderSide.Company, cancellationToken);
        var today = ProfileValidation.Today(market.Value.DefaultTimeZone, time.GetUtcNow());

        return profiles
            .Select(profile =>
            {
                var channel = ShownChannel(profile);
                var price = channel is null ? null : Prices(channel).MinBy(p => long.Parse(p.Price.Amount, System.Globalization.CultureInfo.InvariantCulture));
                var deals = worked.GetValueOrDefault(profile.Id);
                var last = lastOrders.GetValueOrDefault(profile.Id);
                return new MyBloggerResponse(
                    profile.Id,
                    profile.DisplayName,
                    profile.Niche,
                    profile.City,
                    ProfileMapping.MediaUrl(profile.AvatarFileId),
                    channel is null
                        ? null
                        : new CatalogChannelResponse(
                            channel.Platform.ToCode(),
                            channel.Handle,
                            PlatformRules.ProfileUrl(channel.Platform, channel.Handle),
                            channel.Subscribers,
                            channel.AverageViews,
                            channel.StatsPeriodDays,
                            (StatsLevel)(int)channel.StatsVerification,
                            channel.IsOwnershipVerified),
                    price,
                    channel is null ? null : NextFree(profile, channel.Id, today),
                    trust[profile.Id],
                    saved.TryGetValue(profile.Id, out var savedAt) ? savedAt.UtcDateTime : null,
                    deals?.Deals ?? 0,
                    last?.Id,
                    last?.PublishOn);
            })
            .OrderByDescending(b => b.SavedAt ?? worked.GetValueOrDefault(b.ProfileId)?.LastAt.UtcDateTime)
            .ToList();
    }

    public async Task<IReadOnlyList<Guid>> SavedIdsAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.SavedBloggers.AsNoTracking().Where(s => s.UserId == userId).Select(s => s.BloggerProfileId).ToListAsync(cancellationToken);

    public async Task<Result> SaveAsync(Guid userId, Guid profileId, CancellationToken cancellationToken)
    {
        var ownerId = await db.BloggerProfiles.AsNoTracking()
            .Where(p => p.Id == profileId && !db.Users.Any(u => u.Id == p.UserId && u.DeletedAt != null))
            .Select(p => (Guid?)p.UserId)
            .FirstOrDefaultAsync(cancellationToken);
        if (ownerId is null)
        {
            return Result.Failure(ProfileErrors.ProfileNotFound);
        }

        if (ownerId == userId)
        {
            return Result.Failure(SavedBloggerErrors.Self);
        }

        if (await db.SavedBloggers.AnyAsync(s => s.UserId == userId && s.BloggerProfileId == profileId, cancellationToken))
        {
            return Result.Success();
        }

        if (await db.SavedBloggers.CountAsync(s => s.UserId == userId, cancellationToken) >= SavedBlogger.MaxPerUser)
        {
            return Result.Failure(SavedBloggerErrors.TooMany);
        }

        db.SavedBloggers.Add(SavedBlogger.Create(userId, profileId, time.GetUtcNow()));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Двойное нажатие: блогер уже в избранном — этого и хотели.
        }

        return Result.Success();
    }

    public Task RemoveAsync(Guid userId, Guid profileId, CancellationToken cancellationToken) =>
        db.SavedBloggers.Where(s => s.UserId == userId && s.BloggerProfileId == profileId).ExecuteDeleteAsync(cancellationToken);

    /// <summary>Основной аккаунт; у него нет цен — подтверждённый с ценами, чтобы в списке было с чем сравнить.</summary>
    private BloggerChannel? ShownChannel(BloggerProfile profile)
    {
        var main = profile.MainChannel;
        return main is not null && Prices(main).Count > 0
            ? main
            : profile.Channels
                .Where(c => Prices(c).Count > 0)
                .OrderByDescending(c => c.IsOwnershipVerified)
                .ThenByDescending(c => c.Subscribers)
                .FirstOrDefault() ?? main;
    }

    private IReadOnlyList<PriceResponse> Prices(BloggerChannel channel) => market.Value.AdsAllowed(channel.Platform) ? channel.ToPrices() : [];

    private static DateOnly? NextFree(BloggerProfile profile, Guid channelId, DateOnly today) => profile.Availability
        .Where(a => a.ChannelId == channelId && a.To >= today)
        .Select(a => (DateOnly?)(a.From > today ? a.From : today))
        .Min();
}
