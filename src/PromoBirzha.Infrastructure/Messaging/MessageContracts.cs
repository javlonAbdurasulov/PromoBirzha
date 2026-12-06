using System.Text.Json;
using PromoBirzha.Domain.Notifications;

namespace PromoBirzha.Infrastructure.Messaging;

/// <summary>Типы событий — они же routing key. Меняется формат — новая версия (<c>.v2</c>), старая обрабатывается, пока есть в очереди.</summary>
public static class MessageTypes
{
    /// <summary>Письмо конкретному адресу. Тело зашифровано (Data Protection): в нём бывают ссылки с токенами.</summary>
    public const string Email = "email.v1";

    /// <summary>Уведомление пользователю: в приложение и в Telegram. Письмо по нему ставится отдельно, сразу.</summary>
    public const string Notification = "notification.v1";

    /// <summary>Файл загружен в хранилище: проверить тип, убрать метаданные, прогнать антивирус.</summary>
    public const string FileUploaded = "file.v1";

    /// <summary>Оплата через Click прошла: отправить позиции чека в Click и получить ссылку на чек.</summary>
    public const string FiscalReceipt = "fiscal.v1";
}

public sealed record FileUploadedPayload(Guid FileId);

public sealed record FiscalReceiptPayload(Guid ReceiptId);

public sealed record NotificationPayload(
    Guid UserId,
    NotificationCategory Category,
    string Title,
    string Text,
    string Link,
    Guid? OrderId);

internal static class MessageJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
