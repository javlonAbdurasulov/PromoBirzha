using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PromoBirzha.Infrastructure.Persistence;
using RabbitMQ.Client;

namespace PromoBirzha.Infrastructure.Messaging;

/// <summary>
/// Переносит события из outbox в RabbitMQ. Строки берутся с FOR UPDATE SKIP LOCKED — несколько экземпляров API
/// не отправят одно событие дважды; брокер подтверждает каждую публикацию (publisher confirms), и только тогда
/// событие считается отправленным. Брокер недоступен — события ждут в базе и уходят, когда он вернётся.
/// </summary>
internal sealed partial class OutboxPublisher(
    IServiceScopeFactory scopes,
    RabbitMqConnection rabbit,
    OutboxSignal signal,
    IOptions<MessagingOptions> options,
    TimeProvider time,
    ILogger<OutboxPublisher> logger) : BackgroundService
{
    private const int BatchSize = 50;
    private DateTimeOffset _nextCleanup = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        IChannel? channel = null;
        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (channel is not { IsOpen: true })
                {
                    channel = await OpenAsync(settings, stoppingToken);
                }

                var published = await PublishBatchAsync(channel, stoppingToken);
                await CleanupAsync(settings, stoppingToken);
                failures = 0;
                if (published < BatchSize)
                {
                    await signal.WaitAsync(TimeSpan.FromMilliseconds(settings.PollIntervalMs), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                failures++;
                LogPublisherFailed(logger, exception, failures);
                if (channel is not null)
                {
                    await channel.DisposeAsync();
                    channel = null;
                }

                await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, failures * 2)), stoppingToken);
            }
        }

        if (channel is not null)
        {
            await channel.DisposeAsync();
        }
    }

    private async Task<IChannel> OpenAsync(MessagingOptions settings, CancellationToken cancellationToken)
    {
        var connection = await rabbit.GetAsync(cancellationToken);
        var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            cancellationToken);
        await Topology.DeclareAsync(channel, settings, cancellationToken);
        return channel;
    }

    private async Task<int> PublishBatchAsync(IChannel channel, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var now = time.GetUtcNow();
        var batch = await db.OutboxMessages
            .FromSql($"""
                SELECT * FROM outbox_messages
                WHERE "PublishedAt" IS NULL AND "NextAttemptAt" <= {now}
                ORDER BY "CreatedAt"
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        foreach (var message in batch)
        {
            var properties = new BasicProperties
            {
                MessageId = message.Id.ToString(),
                Type = message.Type,
                ContentType = "application/json",
                Persistent = true,
                Timestamp = new AmqpTimestamp(message.CreatedAt.ToUnixTimeSeconds()),
            };

            try
            {
                // С отслеживанием подтверждений вызов ждёт ack брокера; nack или «некуда доставить» — исключение.
                await channel.BasicPublishAsync(
                    exchange: Topology.Events,
                    routingKey: message.Type,
                    mandatory: true,
                    basicProperties: properties,
                    body: Encoding.UTF8.GetBytes(message.Payload),
                    cancellationToken: cancellationToken);
                message.MarkPublished(time.GetUtcNow());
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                message.MarkFailed(exception.GetType().Name + ": " + exception.Message, time.GetUtcNow());
                LogPublishFailed(logger, exception, message.Id, message.Type, message.Attempts);
                if (!channel.IsOpen)
                {
                    break;
                }
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return batch.Count;
    }

    /// <summary>Раз в час удаляет отправленные события и старые отметки обработчиков.</summary>
    private async Task CleanupAsync(MessagingOptions settings, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (now < _nextCleanup)
        {
            return;
        }

        _nextCleanup = now.AddHours(1);
        var before = now.AddHours(-settings.RetentionHours);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.OutboxMessages.Where(m => m.PublishedAt != null && m.PublishedAt < before).ExecuteDeleteAsync(cancellationToken);
        await db.InboxRecords.Where(r => r.ProcessedAt < before).ExecuteDeleteAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Публикатор outbox: RabbitMQ недоступен, попытка {Failures}")]
    private static partial void LogPublisherFailed(ILogger logger, Exception exception, int failures);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Событие {MessageId} ({Type}) не отправлено, попытка {Attempts}")]
    private static partial void LogPublishFailed(ILogger logger, Exception exception, Guid messageId, string type, int attempts);
}
