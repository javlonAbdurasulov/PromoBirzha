using PromoBirzha.Domain.Orders;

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
}
