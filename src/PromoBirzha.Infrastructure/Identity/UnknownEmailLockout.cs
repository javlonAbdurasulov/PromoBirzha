using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PromoBirzha.Infrastructure.Caching;
using StackExchange.Redis;

namespace PromoBirzha.Infrastructure.Identity;

/// <summary>
/// Блокировка входа для почты, которой нет в базе, — та же, что у настоящего аккаунта: после
/// Auth:MaxFailedLoginAttempts неудач подряд — «вход закрыт» на Auth:LockoutDuration. Иначе по ответу
/// 429 было бы видно, что аккаунт существует. Счётчик — в Redis по SHA-256 почты, саму почту не храним.
/// Redis недоступен — блокировки для несуществующих адресов нет (лимит запросов на вход всё равно работает).
/// </summary>
internal sealed partial class UnknownEmailLockout(
    RedisConnection redis,
    IOptions<AuthOptions> options,
    ILogger<UnknownEmailLockout> logger)
{
    private const string Prefix = "auth:unknown-login:";

    /// <summary>Сколько ещё закрыт вход; null — открыт.</summary>
    public async Task<TimeSpan?> RemainingAsync(string normalizedEmail, CancellationToken cancellationToken)
    {
        var database = await redis.GetDatabaseAsync(cancellationToken);
        if (database is null)
        {
            return null;
        }

        try
        {
            var key = Key(normalizedEmail);
            var count = (long?)await database.StringGetAsync(key);
            if (count is null || count < options.Value.MaxFailedLoginAttempts)
            {
                return null;
            }

            var ttl = await database.KeyTimeToLiveAsync(key);
            return ttl is { } left && left > TimeSpan.Zero ? left : null;
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            LogUnavailable(logger, exception);
            return null;
        }
    }

    /// <summary>Учесть неудачу. Вернёт срок блокировки, если эта неудача её включила.</summary>
    public async Task<TimeSpan?> RegisterFailureAsync(string normalizedEmail, CancellationToken cancellationToken)
    {
        var database = await redis.GetDatabaseAsync(cancellationToken);
        if (database is null)
        {
            return null;
        }

        var settings = options.Value;
        try
        {
            var key = Key(normalizedEmail);
            var count = await database.StringIncrementAsync(key);
            if (count >= settings.MaxFailedLoginAttempts)
            {
                // Блокировка отсчитывается от последней неудачи, как у настоящего аккаунта.
                await database.KeyExpireAsync(key, settings.LockoutDuration);
                return settings.LockoutDuration;
            }

            if (count == 1)
            {
                // Неудачи без блокировки забываются через то же время, что и блокировка.
                await database.KeyExpireAsync(key, settings.LockoutDuration);
            }

            return null;
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            LogUnavailable(logger, exception);
            return null;
        }
    }

    private static RedisKey Key(string normalizedEmail) =>
        Prefix + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedEmail)));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis недоступен: блокировка входа для несуществующих адресов пропущена.")]
    private static partial void LogUnavailable(ILogger logger, Exception exception);
}
