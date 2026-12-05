using System.ComponentModel.DataAnnotations;

namespace PromoBirzha.Infrastructure.Messaging;

/// <summary>Доставка событий: outbox → RabbitMQ → обработчики. Адрес брокера — Infrastructure:RabbitMqUri.</summary>
public sealed class MessagingOptions
{
    public const string SectionName = "Messaging";

    /// <summary>Публиковать outbox и обрабатывать очереди в этом процессе. Выключают, например, для миграций.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Как часто проверять outbox, если сигнала о новых событиях не было.</summary>
    [Range(50, 60_000)]
    public int PollIntervalMs { get; set; } = 2000;

    /// <summary>Через сколько секунд повторить событие, которое обработчик не смог выполнить.</summary>
    [Range(1, 3600)]
    public int RetryDelaySeconds { get; set; } = 30;

    /// <summary>Сколько раз пробовать, прежде чем отложить событие в очередь «.dead» для ручного разбора.</summary>
    [Range(1, 50)]
    public int MaxAttempts { get; set; } = 6;

    /// <summary>Сколько хранить уже отправленные события outbox и отметки обработчиков.</summary>
    [Range(1, 720)]
    public int RetentionHours { get; set; } = 72;
}
