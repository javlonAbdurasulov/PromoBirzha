using Microsoft.EntityFrameworkCore;
using PromoBirzha.Application.Notifications;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Infrastructure.Persistence;

namespace PromoBirzha.Infrastructure.Notifications;

internal sealed class NotificationService(AppDbContext db, TimeProvider time) : INotificationService
{
    private const int PageSize = 30;

    public async Task<NotificationsPageResponse> ListAsync(Guid userId, Guid? before, CancellationToken cancellationToken)
    {
        var query = db.Notifications.AsNoTracking().Where(n => n.UserId == userId);
        if (before is { } anchorId)
        {
            var anchor = await db.Notifications.AsNoTracking()
                .Where(n => n.Id == anchorId && n.UserId == userId)
                .Select(n => (DateTimeOffset?)n.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);
            if (anchor is { } at)
            {
                query = query.Where(n => n.CreatedAt < at);
            }
        }

        var page = await query.OrderByDescending(n => n.CreatedAt).Take(PageSize + 1).ToListAsync(cancellationToken);
        var unread = await db.Notifications.CountAsync(n => n.UserId == userId && n.ReadAt == null, cancellationToken);
        return new NotificationsPageResponse(page.Take(PageSize).Select(ToResponse).ToList(), page.Count > PageSize, unread);
    }

    public async Task MarkReadAsync(Guid userId, MarkNotificationsReadRequest request, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var query = db.Notifications.Where(n => n.UserId == userId && n.ReadAt == null);
        if (request.Ids is { Count: > 0 } ids)
        {
            var list = ids.Take(200).ToList();
            query = query.Where(n => list.Contains(n.Id));
        }

        await query.ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), cancellationToken);
    }

    public async Task<NotificationSettingsDto> GetSettingsAsync(Guid userId, CancellationToken cancellationToken) =>
        ToDto(await db.NotificationSettings.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken)
            ?? NotificationSettings.Default(userId));

    public async Task<NotificationSettingsDto> SaveSettingsAsync(Guid userId, NotificationSettingsDto settings, CancellationToken cancellationToken)
    {
        var stored = await db.NotificationSettings.FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);
        if (stored is null)
        {
            stored = NotificationSettings.Default(userId);
            db.NotificationSettings.Add(stored);
        }

        stored.Change(settings.EmailOrders, settings.EmailMessages, settings.EmailMoney, settings.TelegramOrders, settings.TelegramMessages, settings.TelegramMoney, settings.EmailProfile, settings.TelegramProfile);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Две вкладки сохранили одновременно: побеждает последнее сохранение.
            db.ChangeTracker.Clear();
            var existing = await db.NotificationSettings.FirstAsync(s => s.UserId == userId, cancellationToken);
            existing.Change(settings.EmailOrders, settings.EmailMessages, settings.EmailMoney, settings.TelegramOrders, settings.TelegramMessages, settings.TelegramMoney, settings.EmailProfile, settings.TelegramProfile);
            await db.SaveChangesAsync(cancellationToken);
            stored = existing;
        }

        return ToDto(stored);
    }

    internal static NotificationResponse ToResponse(Notification n) =>
        new(n.Id, (NotificationKind)(int)n.Category, n.Title, n.Text, n.Link, n.CreatedAt, n.ReadAt is not null);

    private static NotificationSettingsDto ToDto(NotificationSettings s) =>
        new(s.EmailOrders, s.EmailMessages, s.EmailMoney, s.TelegramOrders, s.TelegramMessages, s.TelegramMoney, s.EmailProfile, s.TelegramProfile);
}
