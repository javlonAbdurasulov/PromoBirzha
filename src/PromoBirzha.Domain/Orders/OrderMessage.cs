using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Orders;

/// <summary>Кто пишет в переписке заказа. Хранится строкой — не переименовывать.</summary>
public enum OrderSide
{
    Company = 1,
    Blogger = 2,

    /// <summary>Модератор: пишет только в споре.</summary>
    Staff = 3,
}

/// <summary>
/// Сообщение в переписке по заказу. Не редактируется и не удаляется: в споре переписка — доказательство.
/// <see cref="ClientId"/> от клиента: повтор отправки после обрыва связи не создаёт дубль.
/// Вложения — проверенные файлы (<see cref="Files.StoredFile"/>), прикреплённые к Id сообщения;
/// с вложениями текст может быть пустым.
/// </summary>
public sealed class OrderMessage : Entity
{
    public const int MaxLength = 2000;
    public const int MaxAttachments = 5;

    private OrderMessage()
    {
    }

    private OrderMessage(Guid orderId, Guid authorUserId, OrderSide side, string text, Guid clientId, DateTimeOffset now)
    {
        OrderId = orderId;
        AuthorUserId = authorUserId;
        Side = side;
        Text = text;
        ClientId = clientId;
        CreatedAt = now;
    }

    public Guid OrderId { get; private set; }

    public Guid AuthorUserId { get; private set; }

    public OrderSide Side { get; private set; }

    public string Text { get; private set; } = string.Empty;

    public Guid ClientId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static OrderMessage Write(Guid orderId, Guid authorUserId, OrderSide side, string text, Guid clientId, DateTimeOffset now, bool hasAttachments = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!hasAttachments)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(text);
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(text.Length, MaxLength);
        return new OrderMessage(orderId, authorUserId, side, text, clientId, now);
    }
}

/// <summary>До какого момента участник прочитал переписку заказа — для счётчика непрочитанных.</summary>
public sealed class OrderReadMark
{
    private OrderReadMark()
    {
    }

    public OrderReadMark(Guid orderId, Guid userId, DateTimeOffset readAt)
    {
        OrderId = orderId;
        UserId = userId;
        ReadAt = readAt;
    }

    public Guid OrderId { get; private set; }

    public Guid UserId { get; private set; }

    public DateTimeOffset ReadAt { get; private set; }

    public void MoveTo(DateTimeOffset readAt)
    {
        if (readAt > ReadAt)
        {
            ReadAt = readAt;
        }
    }
}
