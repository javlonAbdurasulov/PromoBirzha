using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace PromoBirzha.Infrastructure.Caching;

/// <summary>
/// Одно подключение к Redis на процесс. Redis здесь — только ускоритель: если он недоступен,
/// <see cref="GetDatabaseAsync"/> возвращает null, и вызывающий идёт в базу.
/// После неудачи не стучимся снова 30 секунд, чтобы каждый запрос не ждал таймаута.
/// </summary>
internal sealed partial class RedisConnection(IConfiguration configuration, TimeProvider time, ILogger<RedisConnection> logger)
    : IDisposable
{
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private ConnectionMultiplexer? _connection;
    private DateTimeOffset _nextAttempt = DateTimeOffset.MinValue;

    public async Task<IDatabase?> GetDatabaseAsync(CancellationToken cancellationToken)
    {
        if (_connection is { } ready)
        {
            return ready.GetDatabase();
        }

        if (time.GetUtcNow() < _nextAttempt)
        {
            return null;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_connection is { } connected)
            {
                return connected.GetDatabase();
            }

            if (time.GetUtcNow() < _nextAttempt)
            {
                return null;
            }

            var connectionString = configuration.GetConnectionString("Redis");
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                _nextAttempt = DateTimeOffset.MaxValue;
                LogNotConfigured(logger);
                return null;
            }

            try
            {
                var options = ConfigurationOptions.Parse(connectionString);
                options.AbortOnConnectFail = true;
                options.ConnectTimeout = 2000;
                options.SyncTimeout = 1000;
                options.AsyncTimeout = 1000;

                // Пока соединение рвётся, команды не копятся в очереди, а сразу падают — запрос уходит в базу.
                options.BacklogPolicy = BacklogPolicy.FailFast;

                _connection = await ConnectionMultiplexer.ConnectAsync(options);
                return _connection.GetDatabase();
            }
            catch (Exception exception) when (exception is RedisException or TimeoutException)
            {
                _nextAttempt = time.GetUtcNow() + RetryAfterFailure;
                LogUnavailable(logger, exception);
                return null;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _connection?.Dispose();
        _gate.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis недоступен, каталог читается из базы без кэша. Повтор через 30 с.")]
    private static partial void LogUnavailable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "ConnectionStrings:Redis не задана, кэш каталога выключен.")]
    private static partial void LogNotConfigured(ILogger logger);
}
