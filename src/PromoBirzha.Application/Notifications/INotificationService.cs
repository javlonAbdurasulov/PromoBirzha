using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Notifications;

public interface INotificationService
{
    /// <summary>Новые сверху, по 30; <paramref name="before"/> — id самого старого из загруженных.</summary>
    Task<NotificationsPageResponse> ListAsync(Guid userId, Guid? before, CancellationToken cancellationToken);

    Task MarkReadAsync(Guid userId, MarkNotificationsReadRequest request, CancellationToken cancellationToken);

    Task<NotificationSettingsDto> GetSettingsAsync(Guid userId, CancellationToken cancellationToken);

    Task<NotificationSettingsDto> SaveSettingsAsync(Guid userId, NotificationSettingsDto settings, CancellationToken cancellationToken);
}

public interface ITelegramLinkService
{
    Task<TelegramStatusResponse> StatusAsync(Guid userId, CancellationToken cancellationToken);

    Task<Result<TelegramLinkResponse>> CreateLinkAsync(Guid userId, CancellationToken cancellationToken);

    Task UnlinkAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>Новое уведомление — в открытые вкладки пользователя (SignalR).</summary>
public interface INotificationRealtime
{
    Task NotificationAddedAsync(Guid userId, NotificationResponse notification, CancellationToken cancellationToken);
}

public sealed class NoNotificationRealtime : INotificationRealtime
{
    public Task NotificationAddedAsync(Guid userId, NotificationResponse notification, CancellationToken cancellationToken) => Task.CompletedTask;
}
