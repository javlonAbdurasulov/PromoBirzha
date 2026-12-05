namespace PromoBirzha.Infrastructure.Messaging;

/// <summary>
/// Событие, которое надо доставить в RabbitMQ. Пишется в базу той же транзакцией, что и изменение,
/// поэтому не теряется, даже если процесс упал сразу после ответа (transactional outbox, ADR 0014).
/// </summary>
public sealed class OutboxMessage
{
    public const int TypeMaxLength = 64;
    public const int ErrorMaxLength = 1000;

    private OutboxMessage()
    {
    }

    private OutboxMessage(string type, string payload, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7();
        Type = type;
        Payload = payload;
        CreatedAt = now;
        NextAttemptAt = now;
    }

    /// <summary>Он же MessageId в RabbitMQ: по нему обработчики отсеивают повторную доставку.</summary>
    public Guid Id { get; private set; }

    /// <summary>Тип и версия события, он же routing key: <c>email.v1</c>, <c>notification.v1</c>.</summary>
    public string Type { get; private set; } = string.Empty;

    public string Payload { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset NextAttemptAt { get; private set; }

    public DateTimeOffset? PublishedAt { get; private set; }

    public int Attempts { get; private set; }

    public string? LastError { get; private set; }

    public static OutboxMessage Create(string type, string payload, DateTimeOffset now) => new(type, payload, now);

    public void MarkPublished(DateTimeOffset now)
    {
        PublishedAt = now;
        LastError = null;
    }

    /// <summary>Брокер не принял: следующая попытка через 2, 4, 8… секунд, но не реже раза в 5 минут.</summary>
    public void MarkFailed(string error, DateTimeOffset now)
    {
        Attempts++;
        var delay = TimeSpan.FromSeconds(Math.Min(300, Math.Pow(2, Math.Min(Attempts, 9))));
        NextAttemptAt = now + delay;
        LastError = error.Length <= ErrorMaxLength ? error : error[..ErrorMaxLength];
    }
}

/// <summary>Обработчик очереди уже выполнил это событие — повторная доставка (at-least-once) ничего не сделает.</summary>
public sealed class InboxRecord
{
    public const int ConsumerMaxLength = 64;

    private InboxRecord()
    {
    }

    public InboxRecord(string consumer, Guid messageId, DateTimeOffset now)
    {
        Consumer = consumer;
        MessageId = messageId;
        ProcessedAt = now;
    }

    public string Consumer { get; private set; } = string.Empty;

    public Guid MessageId { get; private set; }

    public DateTimeOffset ProcessedAt { get; private set; }
}
