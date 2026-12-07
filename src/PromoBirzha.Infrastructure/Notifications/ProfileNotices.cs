using Microsoft.EntityFrameworkCore;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Persistence;

namespace PromoBirzha.Infrastructure.Notifications;

/// <summary>
/// Уведомления блогеру о решениях модератора по его площадке. Кладутся в outbox в той же транзакции,
/// что и решение: не сохранилось решение — нет и уведомления. Ведут в кабинет блогера, где видна причина.
/// </summary>
internal static class ProfileNotices
{
    private const string CabinetPath = "blogger";

    public static Task OwnershipApprovedAsync(AppDbContext db, Notifier notifier, BloggerChannel channel, CancellationToken cancellationToken) =>
        StageAsync(
            db,
            notifier,
            channel,
            "Площадка подтверждена",
            $"{Name(channel)}: модератор подтвердил, что это ваш аккаунт. Код из описания можно убрать.",
            cancellationToken);

    public static Task OwnershipRejectedAsync(AppDbContext db, Notifier notifier, BloggerChannel channel, CancellationToken cancellationToken) =>
        StageAsync(
            db,
            notifier,
            channel,
            "Площадка не подтверждена",
            $"{Name(channel)}: {Sentence(channel.OwnershipRejectReason)} Исправьте и отправьте на проверку снова.",
            cancellationToken);

    public static Task StatsApprovedAsync(AppDbContext db, Notifier notifier, BloggerChannel channel, CancellationToken cancellationToken) =>
        StageAsync(
            db,
            notifier,
            channel,
            "Статистика подтверждена",
            $"{Name(channel)}: цифры сверены по скриншотам, в каталоге у площадки отметка «проверено по скриншотам».",
            cancellationToken);

    public static Task StatsRejectedAsync(AppDbContext db, Notifier notifier, BloggerChannel channel, string? reason, CancellationToken cancellationToken) =>
        StageAsync(
            db,
            notifier,
            channel,
            "Статистика не подтверждена",
            $"{Name(channel)}: {Sentence(reason)} Пришлите новые скриншоты, когда будут готовы.",
            cancellationToken);

    private static string Name(BloggerChannel channel) => $"{channel.Platform} @{channel.Handle}";

    /// <summary>Причина от модератора — законченным предложением, чтобы дальше шёл совет.</summary>
    private static string Sentence(string? reason)
    {
        var text = string.IsNullOrWhiteSpace(reason) ? "Причина не указана" : reason.Trim();
        return text[^1] is '.' or '!' or '?' ? text : text + ".";
    }

    private static async Task StageAsync(
        AppDbContext db,
        Notifier notifier,
        BloggerChannel channel,
        string title,
        string text,
        CancellationToken cancellationToken)
    {
        var userId = await db.BloggerProfiles
            .Where(p => p.Id == channel.ProfileId)
            .Select(p => (Guid?)p.UserId)
            .FirstOrDefaultAsync(cancellationToken);
        if (userId is null)
        {
            return;
        }

        await notifier.StageAsync(
            userId.Value,
            NotificationCategory.Profile,
            title,
            text,
            CabinetPath,
            $"""
            Здравствуйте!

            {text}
            Подробности — в кабинете блогера в ПромоБирже.
            """,
            orderId: null,
            cancellationToken);
    }
}
