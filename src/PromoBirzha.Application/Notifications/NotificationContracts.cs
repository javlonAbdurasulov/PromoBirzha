using System.Text.Json.Serialization;
using PromoBirzha.Application.Common;

namespace PromoBirzha.Application.Notifications;

[JsonConverter(typeof(CamelCaseEnumConverter<NotificationKind>))]
public enum NotificationKind
{
    Orders = 1,
    Messages = 2,
    Money = 3,
    Profile = 4,
}

/// <param name="Link">Путь в приложении без домена: <c>orders/…</c>, <c>wallet</c>.</param>
public sealed record NotificationResponse(
    Guid Id,
    NotificationKind Kind,
    string Title,
    string Text,
    string Link,
    DateTimeOffset CreatedAt,
    bool Read);

/// <param name="Unread">Сколько непрочитанных всего — для счётчика на колокольчике.</param>
public sealed record NotificationsPageResponse(IReadOnlyList<NotificationResponse> Items, bool HasMore, int Unread);

/// <param name="Ids">Какие отметить прочитанными; пусто или null — все.</param>
public sealed record MarkNotificationsReadRequest(IReadOnlyList<Guid>? Ids);

/// <summary>Куда слать уведомления по категориям. В приложении они есть всегда.</summary>
public sealed record NotificationSettingsDto(
    bool EmailOrders,
    bool EmailMessages,
    bool EmailMoney,
    bool TelegramOrders,
    bool TelegramMessages,
    bool TelegramMoney,
    bool EmailProfile = true,
    bool TelegramProfile = true);

/// <param name="Available">Бот настроен на сервере. Если нет — привязку не предлагаем.</param>
/// <param name="BotUsername">Имя бота без @, чтобы показать «Откройте @…».</param>
public sealed record TelegramStatusResponse(bool Available, string? BotUsername, bool Linked, string? Username, DateTimeOffset? LinkedAt);

/// <param name="Url">Ссылка t.me с одноразовым кодом: открыть и нажать «Start».</param>
public sealed record TelegramLinkResponse(string Url, DateTimeOffset ExpiresAt);
