using System.Text;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace PromoBirzha.Infrastructure.Messaging;

/// <summary>
/// Одно соединение с RabbitMQ на процесс; каналы — у каждого публикатора и обработчика свои.
/// Автовосстановление клиента выключено: оборвалось — каждый цикл сам переподключается и заново объявляет очереди,
/// так поведение предсказуемо и одинаково для всех.
/// </summary>
public sealed class RabbitMqConnection(IOptions<InfrastructureOptions> options) : IAsyncDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;

    public async Task<IConnection> GetAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true } open)
        {
            return open;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_connection is { IsOpen: true } reopened)
            {
                return reopened;
            }

            if (_connection is not null)
            {
                await _connection.DisposeAsync();
            }

            var factory = new ConnectionFactory
            {
                Uri = new Uri(options.Value.RabbitMqUri),
                ClientProvidedName = "promobirzha-api",
                AutomaticRecoveryEnabled = false,
                RequestedConnectionTimeout = TimeSpan.FromSeconds(5),
            };
            _connection = await factory.CreateConnectionAsync(cancellationToken);
            return _connection;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        _lock.Dispose();
    }
}

/// <summary>
/// Схема брокера. События идут в topic-обменник <see cref="Events"/>; у каждой очереди обработчика есть пара:
/// <c>.retry</c> (ждёт <see cref="MessagingOptions.RetryDelaySeconds"/> и возвращает событие) и <c>.dead</c>
/// (события, которые не удалось обработать за <see cref="MessagingOptions.MaxAttempts"/> попыток, — для ручного разбора).
/// </summary>
public static class Topology
{
    public const string Events = "promobirzha.events";
    public const string Retry = "promobirzha.retry";
    public const string Dead = "promobirzha.dead";

    public const string EmailQueue = "email";
    public const string InAppQueue = "notifications.inapp";
    public const string TelegramQueue = "notifications.telegram";
    public const string FileScanQueue = "files.scan";
    public const string FiscalQueue = "payments.fiscal";

    public static readonly IReadOnlyList<(string Queue, string RoutingKey)> Queues =
    [
        (EmailQueue, MessageTypes.Email),
        (InAppQueue, MessageTypes.Notification),
        (TelegramQueue, MessageTypes.Notification),
        (FileScanQueue, MessageTypes.FileUploaded),
        (FiscalQueue, MessageTypes.FiscalReceipt),
    ];

    /// <summary>Объявление идемпотентно: публикатор и обработчики вызывают его при каждом подключении.</summary>
    public static async Task DeclareAsync(IChannel channel, MessagingOptions options, CancellationToken cancellationToken)
    {
        await channel.ExchangeDeclareAsync(exchange: Events, type: ExchangeType.Topic, durable: true, autoDelete: false, cancellationToken: cancellationToken);
        await channel.ExchangeDeclareAsync(exchange: Retry, type: ExchangeType.Direct, durable: true, autoDelete: false, cancellationToken: cancellationToken);
        await channel.ExchangeDeclareAsync(exchange: Dead, type: ExchangeType.Direct, durable: true, autoDelete: false, cancellationToken: cancellationToken);

        foreach (var (queue, routingKey) in Queues)
        {
            // Отказ обработчика (nack без requeue) уводит событие в .retry; там оно ждёт и возвращается в очередь.
            await channel.QueueDeclareAsync(
                queue: queue,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: new Dictionary<string, object?>
                {
                    ["x-dead-letter-exchange"] = Retry,
                    ["x-dead-letter-routing-key"] = queue,
                },
                cancellationToken: cancellationToken);
            await channel.QueueBindAsync(queue: queue, exchange: Events, routingKey: routingKey, cancellationToken: cancellationToken);

            await channel.QueueDeclareAsync(
                queue: queue + ".retry",
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: new Dictionary<string, object?>
                {
                    ["x-message-ttl"] = options.RetryDelaySeconds * 1000,
                    ["x-dead-letter-exchange"] = string.Empty,
                    ["x-dead-letter-routing-key"] = queue,
                },
                cancellationToken: cancellationToken);
            await channel.QueueBindAsync(queue: queue + ".retry", exchange: Retry, routingKey: queue, cancellationToken: cancellationToken);

            await channel.QueueDeclareAsync(queue: queue + ".dead", durable: true, exclusive: false, autoDelete: false, cancellationToken: cancellationToken);
            await channel.QueueBindAsync(queue: queue + ".dead", exchange: Dead, routingKey: queue, cancellationToken: cancellationToken);
        }
    }

    /// <summary>Сколько раз событие уже не удалось обработать в этой очереди — по заголовку x-death, который ставит брокер.</summary>
    public static long FailedAttempts(IDictionary<string, object?>? headers, string queue)
    {
        if (headers is null || !headers.TryGetValue("x-death", out var raw) || raw is not IEnumerable<object?> deaths)
        {
            return 0;
        }

        long total = 0;
        foreach (var death in deaths)
        {
            if (death is IDictionary<string, object?> entry
                && entry.TryGetValue("queue", out var name)
                && Text(name) == queue
                && entry.TryGetValue("reason", out var reason)
                && Text(reason) == "rejected"
                && entry.TryGetValue("count", out var count))
            {
                total += Convert.ToInt64(count, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        return total;
    }

    private static string? Text(object? value) => value switch
    {
        byte[] bytes => Encoding.UTF8.GetString(bytes),
        string text => text,
        _ => null,
    };
}
