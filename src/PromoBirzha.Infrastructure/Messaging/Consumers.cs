using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Abstractions;
using PromoBirzha.Application.Notifications;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Infrastructure.Identity;
using PromoBirzha.Infrastructure.Notifications;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.Infrastructure.Telegram;

namespace PromoBirzha.Infrastructure.Messaging;

/// <summary>Письма: расшифровать и отправить. Отметка ставится после отправки — в худшем случае письмо придёт дважды, но не потеряется.</summary>
internal sealed class EmailConsumer(
    IServiceScopeFactory scopes,
    RabbitMqConnection rabbit,
    IOptions<MessagingOptions> options,
    ILogger<EmailConsumer> logger) : QueueConsumer(scopes, rabbit, options, logger)
{
    protected override string Queue => Topology.EmailQueue;

    protected override async Task HandleAsync(IServiceProvider services, Guid messageId, string body, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<AppDbContext>();
        if (await Inbox.SeenAsync(db, Queue, messageId, cancellationToken))
        {
            return;
        }

        var message = services.GetRequiredService<EmailSealing>().Open(body);
        await services.GetRequiredService<IEmailSender>().SendAsync(message, cancellationToken);
        await MarkDoneAsync(db, messageId, services.GetRequiredService<TimeProvider>().GetUtcNow(), cancellationToken);
    }

    private async Task MarkDoneAsync(AppDbContext db, Guid messageId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        Inbox.Add(db, Queue, messageId, now);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (Inbox.IsDuplicate(exception))
        {
            // Параллельная доставка уже отметила.
        }
    }
}

/// <summary>Уведомление в приложении: запись и отметка — одной транзакцией, затем — в открытые вкладки.</summary>
internal sealed class InAppNotificationConsumer(
    IServiceScopeFactory scopes,
    RabbitMqConnection rabbit,
    IOptions<MessagingOptions> options,
    ILogger<InAppNotificationConsumer> logger) : QueueConsumer(scopes, rabbit, options, logger)
{
    protected override string Queue => Topology.InAppQueue;

    protected override async Task HandleAsync(IServiceProvider services, Guid messageId, string body, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<NotificationPayload>(body, MessageJson.Options)
            ?? throw new InvalidOperationException("Пустое уведомление.");
        var db = services.GetRequiredService<AppDbContext>();
        if (await Inbox.SeenAsync(db, Queue, messageId, cancellationToken))
        {
            return;
        }

        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var notification = Notification.Create(messageId, payload.UserId, payload.Category, payload.Title, payload.Text, payload.Link, payload.OrderId, now);
        db.Notifications.Add(notification);
        Inbox.Add(db, Queue, messageId, now);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (Inbox.IsDuplicate(exception))
        {
            return;
        }

        await services.GetRequiredService<INotificationRealtime>()
            .NotificationAddedAsync(payload.UserId, NotificationService.ToResponse(notification), cancellationToken);
    }
}

/// <summary>
/// Уведомление в Telegram, если чат привязан и категория включена. Пользователь заблокировал бота — привязка снимается,
/// чтобы не стучаться впустую. Сбой Telegram — исключение и повтор позже.
/// </summary>
internal sealed class TelegramNotificationConsumer(
    IServiceScopeFactory scopes,
    RabbitMqConnection rabbit,
    IOptions<MessagingOptions> options,
    ILogger<TelegramNotificationConsumer> logger) : QueueConsumer(scopes, rabbit, options, logger)
{
    protected override string Queue => Topology.TelegramQueue;

    protected override async Task HandleAsync(IServiceProvider services, Guid messageId, string body, CancellationToken cancellationToken)
    {
        var bot = services.GetRequiredService<ITelegramBot>();
        if (!bot.Enabled)
        {
            return;
        }

        var payload = JsonSerializer.Deserialize<NotificationPayload>(body, MessageJson.Options)
            ?? throw new InvalidOperationException("Пустое уведомление.");
        var db = services.GetRequiredService<AppDbContext>();
        var link = await db.TelegramLinks.AsNoTracking().FirstOrDefaultAsync(l => l.UserId == payload.UserId, cancellationToken);
        if (link is null || await Inbox.SeenAsync(db, Queue, messageId, cancellationToken))
        {
            return;
        }

        var settings = await db.NotificationSettings.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == payload.UserId, cancellationToken)
            ?? NotificationSettings.Default(payload.UserId);
        if (!settings.ByTelegram(payload.Category))
        {
            return;
        }

        var frontend = services.GetRequiredService<IOptions<AuthOptions>>().Value.FrontendBaseUrl.TrimEnd('/');
        var text = $"{payload.Title}\n\n{payload.Text}\n\n{frontend}/{payload.Link.TrimStart('/')}";
        var sent = await bot.SendMessageAsync(link.ChatId, text, cancellationToken);
        if (sent == TelegramSendResult.Blocked)
        {
            await db.TelegramLinks.Where(l => l.UserId == link.UserId && l.ChatId == link.ChatId).ExecuteDeleteAsync(cancellationToken);
            return;
        }

        Inbox.Add(db, Queue, messageId, services.GetRequiredService<TimeProvider>().GetUtcNow());
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (Inbox.IsDuplicate(exception))
        {
            // Параллельная доставка уже отметила.
        }
    }
}
