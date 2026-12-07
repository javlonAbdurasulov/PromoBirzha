using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Notifications;

/// <summary>О чём уведомление. По категориям человек включает и выключает каналы. Хранится строкой — не переименовывать.</summary>
public enum NotificationCategory
{
    /// <summary>Новый заказ, принят, пост вышел, спор, отмена.</summary>
    Orders = 1,

    /// <summary>Новые сообщения в переписке заказа.</summary>
    Messages = 2,

    /// <summary>Оплата пришла, выплата отправлена или не прошла.</summary>
    Money = 3,

    /// <summary>Решения модератора по площадкам и статистике, новые отзывы.</summary>
    Profile = 4,
}

/// <summary>
/// Уведомление в приложении (колокольчик). Создаётся обработчиком очереди из события outbox;
/// <see cref="SourceId"/> — id события, поэтому повторная доставка не создаёт дубль.
/// </summary>
public sealed class Notification : Entity
{
    public const int TitleMaxLength = 200;
    public const int TextMaxLength = 500;
    public const int LinkMaxLength = 300;

    private Notification()
    {
    }

    private Notification(Guid sourceId, Guid userId, NotificationCategory category, string title, string text, string link, Guid? orderId, DateTimeOffset now)
    {
        SourceId = sourceId;
        UserId = userId;
        Category = category;
        Title = title;
        Text = text;
        Link = link;
        OrderId = orderId;
        CreatedAt = now;
    }

    public Guid SourceId { get; private set; }

    public Guid UserId { get; private set; }

    public NotificationCategory Category { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string Text { get; private set; } = string.Empty;

    /// <summary>Путь в приложении без домена, например <c>orders/…</c>.</summary>
    public string Link { get; private set; } = string.Empty;

    public Guid? OrderId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ReadAt { get; private set; }

    public static Notification Create(Guid sourceId, Guid userId, NotificationCategory category, string title, string text, string link, Guid? orderId, DateTimeOffset now) =>
        new(sourceId, userId, category, Cut(title, TitleMaxLength), Cut(text, TextMaxLength), Cut(link, LinkMaxLength), orderId, now);

    public void MarkRead(DateTimeOffset now) => ReadAt ??= now;

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..(max - 1)] + "…";
}

/// <summary>
/// Какие уведомления куда слать. В приложении — всегда; почта и Telegram — по категориям.
/// Письма о безопасности аккаунта (вход, пароль, почта) не отключаются и здесь не настраиваются.
/// </summary>
public sealed class NotificationSettings
{
    private NotificationSettings()
    {
    }

    private NotificationSettings(Guid userId) => UserId = userId;

    public Guid UserId { get; private set; }

    public bool EmailOrders { get; private set; } = true;

    /// <summary>Сообщений бывает много — письмом по умолчанию не шлём, только в приложении и Telegram.</summary>
    public bool EmailMessages { get; private set; }

    public bool EmailMoney { get; private set; } = true;

    public bool TelegramOrders { get; private set; } = true;

    public bool TelegramMessages { get; private set; } = true;

    public bool TelegramMoney { get; private set; } = true;

    public bool EmailProfile { get; private set; } = true;

    public bool TelegramProfile { get; private set; } = true;

    /// <summary>Значения по умолчанию для того, кто ещё ничего не настраивал.</summary>
    public static NotificationSettings Default(Guid userId) => new(userId);

    public void Change(
        bool emailOrders,
        bool emailMessages,
        bool emailMoney,
        bool telegramOrders,
        bool telegramMessages,
        bool telegramMoney,
        bool emailProfile = true,
        bool telegramProfile = true)
    {
        EmailProfile = emailProfile;
        TelegramProfile = telegramProfile;
        EmailOrders = emailOrders;
        EmailMessages = emailMessages;
        EmailMoney = emailMoney;
        TelegramOrders = telegramOrders;
        TelegramMessages = telegramMessages;
        TelegramMoney = telegramMoney;
    }

    public bool ByEmail(NotificationCategory category) => category switch
    {
        NotificationCategory.Orders => EmailOrders,
        NotificationCategory.Messages => EmailMessages,
        NotificationCategory.Money => EmailMoney,
        NotificationCategory.Profile => EmailProfile,
        _ => false,
    };

    public bool ByTelegram(NotificationCategory category) => category switch
    {
        NotificationCategory.Orders => TelegramOrders,
        NotificationCategory.Messages => TelegramMessages,
        NotificationCategory.Money => TelegramMoney,
        NotificationCategory.Profile => TelegramProfile,
        _ => false,
    };
}

/// <summary>Аккаунт привязан к чату с ботом. Один чат — один аккаунт, один аккаунт — один чат.</summary>
public sealed class TelegramLink
{
    public const int UsernameMaxLength = 64;

    private TelegramLink()
    {
    }

    private TelegramLink(Guid userId, long chatId, string? username, DateTimeOffset now)
    {
        UserId = userId;
        ChatId = chatId;
        Username = username;
        LinkedAt = now;
    }

    public Guid UserId { get; private set; }

    public long ChatId { get; private set; }

    public string? Username { get; private set; }

    public DateTimeOffset LinkedAt { get; private set; }

    public static TelegramLink Create(Guid userId, long chatId, string? username, DateTimeOffset now) =>
        new(userId, chatId, username is { Length: > UsernameMaxLength } ? username[..UsernameMaxLength] : username, now);
}
