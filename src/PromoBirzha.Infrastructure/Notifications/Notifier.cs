using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Abstractions;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Infrastructure.Identity;
using PromoBirzha.Infrastructure.Messaging;
using PromoBirzha.Infrastructure.Persistence;

namespace PromoBirzha.Infrastructure.Notifications;

/// <summary>
/// Уведомление пользователю о заказе или деньгах. Ставится в outbox той же транзакцией, что и само изменение:
/// вызывать до SaveChanges. Дальше: в приложении — всегда; письмом и в Telegram — если включено в настройках.
/// </summary>
internal sealed class Notifier(AppDbContext db, Outbox outbox, IEmailOutbox emails, IOptions<AuthOptions> auth)
{
    public string Link(string path) => auth.Value.FrontendBaseUrl.TrimEnd('/') + "/" + path.TrimStart('/');

    /// <param name="title">Заголовок: тема письма, первая строка в Telegram и в приложении.</param>
    /// <param name="text">Одно-два предложения для приложения и Telegram.</param>
    /// <param name="path">Куда ведёт уведомление: путь в приложении без домена.</param>
    /// <param name="emailBody">Полный текст письма.</param>
    public async Task StageAsync(
        Guid userId,
        NotificationCategory category,
        string title,
        string text,
        string path,
        string emailBody,
        Guid? orderId,
        CancellationToken cancellationToken)
    {
        // Удалённому аккаунту ничего не шлём: почта у него — заглушка, Telegram отвязан.
        var email = await db.Users.Where(u => u.Id == userId && u.DeletedAt == null).Select(u => u.Email).FirstOrDefaultAsync(cancellationToken);
        if (email is null)
        {
            return;
        }

        var settings = await db.NotificationSettings.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken)
            ?? NotificationSettings.Default(userId);
        if (settings.ByEmail(category))
        {
            emails.Enqueue(new EmailMessage(email, title, emailBody));
        }

        outbox.Add(MessageTypes.Notification, new NotificationPayload(userId, category, title, text, path.TrimStart('/'), orderId));
    }
}
