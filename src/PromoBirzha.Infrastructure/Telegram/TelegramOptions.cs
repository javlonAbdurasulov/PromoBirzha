using System.ComponentModel.DataAnnotations;

namespace PromoBirzha.Infrastructure.Telegram;

public enum TelegramMode
{
    /// <summary>Бота нет: привязку не предлагаем, уведомления в Telegram не уходят.</summary>
    Off = 0,

    /// <summary>Прод: Telegram сам присылает сообщения боту на /api/telegram/webhook с секретным заголовком.</summary>
    Webhook = 1,

    /// <summary>Разработка: API сам спрашивает Telegram о новых сообщениях (getUpdates), публичный адрес не нужен.</summary>
    Polling = 2,
}

/// <summary>
/// Бот уведомлений. Токен и секрет — только из переменных окружения или user-secrets
/// (<c>Telegram__BotToken</c>, <c>Telegram__WebhookSecret</c>), в git и логи не попадают.
/// </summary>
public sealed class TelegramOptions
{
    public const string SectionName = "Telegram";

    public TelegramMode Mode { get; set; } = TelegramMode.Off;

    /// <summary>Токен от @BotFather.</summary>
    public string? BotToken { get; set; }

    /// <summary>Имя бота без @ — для ссылки t.me/имя?start=код.</summary>
    public string? BotUsername { get; set; }

    /// <summary>Секрет, который Telegram присылает в X-Telegram-Bot-Api-Secret-Token. Не короче 32 символов.</summary>
    public string? WebhookSecret { get; set; }

    [Range(1, 60)]
    public int LinkLifetimeMinutes { get; set; } = 10;

    /// <summary>Адрес Bot API; меняют только в тестах.</summary>
    [Required]
    [Url]
    public string ApiBaseUrl { get; set; } = "https://api.telegram.org/";

    public bool Enabled => Mode != TelegramMode.Off;
}
