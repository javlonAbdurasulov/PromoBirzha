using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using PromoBirzha.Infrastructure.Caching;
using StackExchange.Redis;

namespace PromoBirzha.Infrastructure.Stats;

/// <summary>
/// Счётчики в Redis (ADR 0028). Ключи по дням (ташкентским) и живут 9 дней — для «за 7 дней» хватает с запасом.
/// - посетители профиля — HyperLogLog: считает разных посетителей, не храня их самих (только «отпечаток» хэша);
/// - показы в поиске — обычный счётчик на профиль и день;
/// - выбор тематики в фильтре — сортированное множество на день.
/// Redis недоступен — запись молча пропускается, чтение возвращает null (в кабинете: «цифры временно недоступны»).
/// </summary>
internal sealed partial class StatsCounters(RedisConnection redis, ILogger<StatsCounters> logger)
{
    private static readonly TimeSpan Keep = TimeSpan.FromDays(9);

    public async Task RecordVisitAsync(Guid profileId, DateOnly day, string visitor, CancellationToken cancellationToken)
    {
        var database = await redis.GetDatabaseAsync(cancellationToken);
        if (database is null)
        {
            return;
        }

        try
        {
            var key = VisitorsKey(profileId, day);
            await database.HyperLogLogAddAsync(key, Fingerprint(visitor, day));
            await database.KeyExpireAsync(key, Keep);
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            LogFailed(logger, "просмотр профиля", exception);
        }
    }

    public async Task RecordShownAsync(IReadOnlyCollection<Guid> profileIds, DateOnly day, CancellationToken cancellationToken)
    {
        if (profileIds.Count == 0)
        {
            return;
        }

        var database = await redis.GetDatabaseAsync(cancellationToken);
        if (database is null)
        {
            return;
        }

        try
        {
            // Одной пачкой: 20 строк страницы — один обмен с Redis, а не сорок.
            var batch = database.CreateBatch();
            var pending = new List<Task>(profileIds.Count * 2);
            foreach (var id in profileIds)
            {
                var key = ShownKey(id, day);
                pending.Add(batch.StringIncrementAsync(key));
                pending.Add(batch.KeyExpireAsync(key, Keep));
            }

            batch.Execute();
            await Task.WhenAll(pending);
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            LogFailed(logger, "показы в поиске", exception);
        }
    }

    public async Task RecordTopicAsync(string topic, DateOnly day, CancellationToken cancellationToken)
    {
        var database = await redis.GetDatabaseAsync(cancellationToken);
        if (database is null)
        {
            return;
        }

        try
        {
            var key = TopicsKey(day);
            await database.SortedSetIncrementAsync(key, topic, 1);
            await database.KeyExpireAsync(key, Keep);
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            LogFailed(logger, "тематика в поиске", exception);
        }
    }

    /// <summary>Разные посетители профиля и показы в поиске за <paramref name="days"/> дней по сегодня; null — Redis недоступен.</summary>
    public async Task<(long Visitors, long Shown)?> ProfileAsync(Guid profileId, DateOnly today, int days, CancellationToken cancellationToken)
    {
        var database = await redis.GetDatabaseAsync(cancellationToken);
        if (database is null)
        {
            return null;
        }

        try
        {
            var period = Enumerable.Range(0, days).Select(offset => today.AddDays(-offset)).ToList();
            var visitors = await database.HyperLogLogLengthAsync(period.Select(day => VisitorsKey(profileId, day)).ToArray());
            var shown = await database.StringGetAsync(period.Select(day => ShownKey(profileId, day)).ToArray());
            return (visitors, shown.Sum(value => value.HasValue ? (long)value : 0));
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            LogFailed(logger, "чтение счётчиков", exception);
            return null;
        }
    }

    /// <summary>Сколько раз выбирали каждую тематику за <paramref name="days"/> дней; пусто — Redis недоступен или выбора не было.</summary>
    public async Task<IReadOnlyDictionary<string, int>> TopicsAsync(DateOnly today, int days, CancellationToken cancellationToken)
    {
        var totals = new Dictionary<string, int>(StringComparer.Ordinal);
        var database = await redis.GetDatabaseAsync(cancellationToken);
        if (database is null)
        {
            return totals;
        }

        try
        {
            for (var offset = 0; offset < days; offset++)
            {
                foreach (var entry in await database.SortedSetRangeByRankWithScoresAsync(TopicsKey(today.AddDays(-offset))))
                {
                    var topic = entry.Element.ToString();
                    totals[topic] = totals.GetValueOrDefault(topic) + (int)entry.Score;
                }
            }
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            LogFailed(logger, "чтение тематик", exception);
        }

        return totals;
    }

    private static string Day(DateOnly day) => day.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static RedisKey VisitorsKey(Guid profileId, DateOnly day) => $"stats:visitors:{profileId:N}:{Day(day)}";

    private static RedisKey ShownKey(Guid profileId, DateOnly day) => $"stats:shown:{profileId:N}:{Day(day)}";

    private static RedisKey TopicsKey(DateOnly day) => $"stats:topics:{Day(day)}";

    /// <summary>Адрес и браузер посетителя в Redis не попадают — только хэш, и тот HyperLogLog не хранит.</summary>
    private static string Fingerprint(string visitor, DateOnly day) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{visitor}|{Day(day)}")).AsSpan(0, 16));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Счётчики: {Operation} не удалось, работаем без них.")]
    private static partial void LogFailed(ILogger logger, string operation, Exception exception);
}
