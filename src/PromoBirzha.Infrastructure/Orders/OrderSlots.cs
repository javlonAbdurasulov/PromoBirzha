using Microsoft.EntityFrameworkCore;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Persistence;

namespace PromoBirzha.Infrastructure.Orders;

/// <summary>
/// Слоты (ADR 0023): место в дне занимает заказ, за который заплатили и который не сорвался до выхода поста.
/// Заявки без оплаты, отказы, отмены и просрочки места не занимают.
/// </summary>
internal static class OrderSlots
{
    public static IQueryable<Order> TakingSlot(this IQueryable<Order> orders) =>
        orders.Where(o => o.Status == OrderStatus.Accepted
            || o.Status == OrderStatus.Published
            || o.Status == OrderStatus.Disputed
            || o.Status == OrderStatus.Completed);

    /// <summary>
    /// Сколько реклам формата помещается в день. Заказ со своей ценой (<paramref name="ownTerms"/>, из задания или предложения)
    /// возможен и для формата, которого нет в прайсе: тогда место одно.
    /// </summary>
    public static int DayLimit(BloggerProfile profile, Guid channelId, AdFormat format, DateOnly day, bool ownTerms)
    {
        var limit = profile.DailyLimitOn(channelId, format, day);
        return ownTerms && limit == 0 ? 1 : limit;
    }

    /// <summary>
    /// Все места в дне заняты — для заказа со своей ценой. Это подсказка вовремя, а не защита: два заказа на одно место
    /// не пропускает <see cref="OrderService"/>, когда занимает день вместе с заморозкой денег.
    /// </summary>
    public static async Task<bool> IsFullAsync(
        this AppDbContext db, BloggerProfile profile, Guid channelId, AdFormat format, DateOnly day, CancellationToken cancellationToken) =>
        await db.Orders.TakingSlot().CountAsync(o => o.ChannelId == channelId && o.Format == format && o.PublishOn == day, cancellationToken)
            >= DayLimit(profile, channelId, format, day, ownTerms: true);

    /// <summary>Профиль со всем, что нужно для проверки дня: свободные даты, места, прайс.</summary>
    public static IQueryable<BloggerProfile> WithDays(this IQueryable<BloggerProfile> profiles) => profiles.AsNoTracking()
        .Include(p => p.Availability)
        .Include(p => p.DayLimits)
        .Include(p => p.Channels).ThenInclude(c => c.Prices)
        .AsSplitQuery();
}
