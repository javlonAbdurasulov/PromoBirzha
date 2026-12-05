using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace PromoBirzha.Infrastructure.Caching;

/// <summary>Результат поиска в кэше: значение (если есть) и ключ, под которым сохранять свежее.</summary>
internal readonly record struct CacheLookup(string? Json, string? StorageKey);

/// <summary>
/// Кэш каталога. Сброс — через «поколение»: все ключи содержат номер поколения, а любое изменение профилей
/// увеличивает его на один. Старые ключи никто больше не читает, они истекают сами — не нужно искать и удалять их.
/// </summary>
internal interface ICatalogCache
{
    Task<CacheLookup> LookupAsync(string key, CancellationToken cancellationToken);

    Task StoreAsync(string storageKey, string json, TimeSpan ttl, CancellationToken cancellationToken);

    Task InvalidateAsync(CancellationToken cancellationToken);
}

internal sealed partial class RedisCatalogCache(RedisConnection redis, ILogger<RedisCatalogCache> logger) : ICatalogCache
{
    public const string GenerationKey = "catalog:generation";

    public async Task<CacheLookup> LookupAsync(string key, CancellationToken cancellationToken)
    {
        var database = await redis.GetDatabaseAsync(cancellationToken);
        if (database is null)
        {
            return default;
        }

        try
        {
            var generation = (long?)await database.StringGetAsync(GenerationKey) ?? 0;
            var storageKey = $"catalog:{generation}:{key}";
            var value = await database.StringGetAsync(storageKey);
            return new CacheLookup(value.HasValue ? value.ToString() : null, storageKey);
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            LogFailed(logger, "чтение", exception);
            return default;
        }
    }

    public async Task StoreAsync(string storageKey, string json, TimeSpan ttl, CancellationToken cancellationToken)
    {
        var database = await redis.GetDatabaseAsync(cancellationToken);
        if (database is null)
        {
            return;
        }

        try
        {
            await database.StringSetAsync(storageKey, json, ttl);
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            LogFailed(logger, "запись", exception);
        }
    }

    public async Task InvalidateAsync(CancellationToken cancellationToken)
    {
        var database = await redis.GetDatabaseAsync(cancellationToken);
        if (database is null)
        {
            return;
        }

        try
        {
            await database.StringIncrementAsync(GenerationKey);
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            // Не смогли сбросить — старые страницы проживут до конца срока (Catalog:CacheSeconds).
            LogFailed(logger, "сброс", exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Кэш каталога: {Operation} не удалось, работаем без кэша.")]
    private static partial void LogFailed(ILogger logger, string operation, Exception exception);
}
