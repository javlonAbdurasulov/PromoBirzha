using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using PromoBirzha.Infrastructure.Persistence;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace PromoBirzha.Infrastructure.Messaging;

/// <summary>
/// Обработчик одной очереди. Успех — ack. Ошибка — nack: событие уходит в <c>.retry</c> и возвращается через
/// <see cref="MessagingOptions.RetryDelaySeconds"/>; после <see cref="MessagingOptions.MaxAttempts"/> неудач —
/// в <c>.dead</c>. Доставка «хотя бы один раз», поэтому наследники отсеивают повторы через <see cref="Inbox"/>.
/// </summary>
internal abstract partial class QueueConsumer(
    IServiceScopeFactory scopes,
    RabbitMqConnection rabbit,
    IOptions<MessagingOptions> options,
    ILogger logger) : BackgroundService
{
    /// <summary>Сколько событий обработчик берёт сразу. Тяжёлым обработчикам (проверка файлов) — меньше.</summary>
    protected virtual ushort Prefetch => 8;

    protected abstract string Queue { get; }

    /// <summary>Выполнить событие. Исключение — повторить позже.</summary>
    protected abstract Task HandleAsync(IServiceProvider services, Guid messageId, string body, CancellationToken cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var connection = await rabbit.GetAsync(stoppingToken);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
                await Topology.DeclareAsync(channel, settings, stoppingToken);
                await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: Prefetch, global: false, cancellationToken: stoppingToken);

                var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                channel.ChannelShutdownAsync += (_, _) =>
                {
                    closed.TrySetResult();
                    return Task.CompletedTask;
                };

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += (_, delivery) => OnReceivedAsync(channel, delivery, settings, stoppingToken);
                await channel.BasicConsumeAsync(queue: Queue, autoAck: false, consumer: consumer, cancellationToken: stoppingToken);
                failures = 0;

                await closed.Task.WaitAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                failures++;
                LogConsumerFailed(logger, exception, Queue, failures);
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, failures * 2)), stoppingToken);
            }
        }
    }

    private async Task OnReceivedAsync(IChannel channel, BasicDeliverEventArgs delivery, MessagingOptions settings, CancellationToken stoppingToken)
    {
        var messageId = Guid.TryParse(delivery.BasicProperties.MessageId, out var id) ? id : Guid.Empty;
        try
        {
            var body = System.Text.Encoding.UTF8.GetString(delivery.Body.Span);
            await using (var scope = scopes.CreateAsyncScope())
            {
                await HandleAsync(scope.ServiceProvider, messageId, body, stoppingToken);
            }

            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken: stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Остановка: без ack брокер вернёт событие в очередь, его обработает следующий запуск.
        }
        catch (Exception exception)
        {
            var attempt = Topology.FailedAttempts(delivery.BasicProperties.Headers, Queue) + 1;
            if (attempt >= settings.MaxAttempts)
            {
                LogGaveUp(logger, exception, Queue, messageId, attempt);
                await channel.BasicPublishAsync(
                    exchange: Topology.Dead,
                    routingKey: Queue,
                    mandatory: false,
                    basicProperties: new BasicProperties(delivery.BasicProperties),
                    body: delivery.Body,
                    cancellationToken: stoppingToken);
                await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken: stoppingToken);
            }
            else
            {
                LogWillRetry(logger, exception, Queue, messageId, attempt);
                await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Очередь {Queue}: нет связи с RabbitMQ, попытка {Failures}")]
    private static partial void LogConsumerFailed(ILogger logger, Exception exception, string queue, int failures);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Очередь {Queue}: событие {MessageId} не обработано, попытка {Attempt}, повторим позже")]
    private static partial void LogWillRetry(ILogger logger, Exception exception, string queue, Guid messageId, long attempt);

    [LoggerMessage(Level = LogLevel.Error, Message = "Очередь {Queue}: событие {MessageId} не обработано за {Attempt} попыток, отложено в .dead")]
    private static partial void LogGaveUp(ILogger logger, Exception exception, string queue, Guid messageId, long attempt);
}

/// <summary>Отметки «это событие этот обработчик уже выполнил».</summary>
internal static class Inbox
{
    public static Task<bool> SeenAsync(AppDbContext db, string consumer, Guid messageId, CancellationToken cancellationToken) =>
        db.InboxRecords.AnyAsync(r => r.Consumer == consumer && r.MessageId == messageId, cancellationToken);

    /// <summary>Добавить отметку в текущую транзакцию. Параллельная доставка того же события упрётся в первичный ключ.</summary>
    public static void Add(AppDbContext db, string consumer, Guid messageId, DateTimeOffset now) =>
        db.InboxRecords.Add(new InboxRecord(consumer, messageId, now));

    public static bool IsDuplicate(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
