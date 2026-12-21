using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Domain.Reviews;

namespace PromoBirzha.Infrastructure.Caching;

/// <summary>
/// Сбрасывает кэш каталога после любого сохранения, которое меняет то, что видно в каталоге:
/// анкету, площадки, цены, свободные даты, подтверждение владения, отзывы и выполненные заказы (число сделок). Так сброс не зависит от того,
/// какой сервис сохранял, — его нельзя забыть в новом коде.
/// </summary>
internal sealed class CatalogInvalidationInterceptor(ICatalogCache cache) : SaveChangesInterceptor
{
    private static readonly ConditionalWeakTable<DbContext, object> Pending = new();
    private static readonly object Marker = new();

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Remember(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Remember(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        if (Take(eventData.Context))
        {
            cache.InvalidateAsync(CancellationToken.None).GetAwaiter().GetResult();
        }

        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        if (Take(eventData.Context))
        {
            // Без токена запроса: изменения уже в базе, сброс кэша не должен отменяться вместе с запросом.
            await cache.InvalidateAsync(CancellationToken.None);
        }

        return result;
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => Take(eventData.Context);

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Take(eventData.Context);
        return Task.CompletedTask;
    }

    private static void Remember(DbContext? context)
    {
        if (context is not null && TouchesCatalog(context))
        {
            Pending.AddOrUpdate(context, Marker);
        }
    }

    private static bool Take(DbContext? context) => context is not null && Pending.Remove(context);

    private static bool TouchesCatalog(DbContext context) => context.ChangeTracker.Entries().Any(entry =>
        (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
            && entry.Entity is BloggerProfile or BloggerChannel or ChannelPrice or AvailabilityInterval or DayLimit or Review)
        || (entry.Entity is Order && entry.State == EntityState.Modified
                && entry.Property(nameof(Order.Status)).IsModified
                && (OrderStatus)entry.Property(nameof(Order.Status)).CurrentValue! == OrderStatus.Completed));
}
