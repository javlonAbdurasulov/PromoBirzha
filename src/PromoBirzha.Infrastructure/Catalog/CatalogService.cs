using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using PromoBirzha.Application.Catalog;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Application.Reviews;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Caching;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.Infrastructure.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Catalog;

internal sealed class CatalogService(
    AppDbContext db,
    ICatalogCache cache,
    IOptions<MarketOptions> market,
    IOptions<CatalogOptions> options,
    TimeProvider time) : ICatalogService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private MarketOptions Market => market.Value;

    public async Task<Result<CatalogPageResponse>> SearchAsync(CatalogQuery query, CancellationToken cancellationToken)
    {
        var today = ProfileValidation.Today(Market.DefaultTimeZone, time.GetUtcNow());
        var parsed = CatalogFilter.Parse(query, today);
        if (parsed.IsFailure)
        {
            return Result.Failure<CatalogPageResponse>(parsed.Error);
        }

        var filter = parsed.Value;
        if (!Market.AdsAllowed(filter.Platform))
        {
            return Result.Failure<CatalogPageResponse>(FieldErrors.Single("platform", "Реклама на этой площадке запрещена на рынке."));
        }

        var page = await CachedAsync(
            "search:v3:" + filter.CacheKey(today),
            () => LoadPageAsync(filter, today, cancellationToken),
            cancellationToken);
        return Result.Success(page);
    }

    public async Task<Result<CatalogFacetsResponse>> GetFacetsAsync(string? platform, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var parsed = CatalogFilter.ParsePlatform(platform, errors);
        if (errors.HasErrors)
        {
            return Result.Failure<CatalogFacetsResponse>(errors.ToError());
        }

        if (!Market.AdsAllowed(parsed))
        {
            return Result.Success(new CatalogFacetsResponse(parsed.ToCode(), [], []));
        }

        var facets = await CachedAsync(
            "facets:v2:" + parsed,
            async () => new CatalogFacetsResponse(
                parsed.ToCode(),
                await LoadFacetAsync("City", parsed, cancellationToken),
                await LoadFacetAsync("Niche", parsed, cancellationToken)),
            cancellationToken);
        return Result.Success(facets);
    }

    /// <summary>
    /// Кэш «сначала Redis, потом база». Поколение кэша читается до запроса в базу: если профили изменятся,
    /// пока мы читаем, результат запишется под старое поколение и никому не попадётся.
    /// Redis недоступен — просто идём в базу.
    /// </summary>
    private async Task<T> CachedAsync<T>(string key, Func<Task<T>> load, CancellationToken cancellationToken)
    {
        var ttl = TimeSpan.FromSeconds(options.Value.CacheSeconds);
        if (ttl == TimeSpan.Zero)
        {
            return await load();
        }

        var lookup = await cache.LookupAsync(key, cancellationToken);
        if (lookup.Json is { } cached && JsonSerializer.Deserialize<T>(cached, Json) is { } hit)
        {
            return hit;
        }

        var value = await load();
        if (lookup.StorageKey is { } storageKey)
        {
            await cache.StoreAsync(storageKey, JsonSerializer.Serialize(value, Json), ttl, cancellationToken);
        }

        return value;
    }

    private async Task<CatalogPageResponse> LoadPageAsync(CatalogFilter filter, DateOnly today, CancellationToken cancellationToken)
    {
        var (sql, parameters) = CatalogSql.Search(filter, Market.Currency, today);
        var rows = await ReadAsync(sql, parameters, ReadCatalogRow, cancellationToken);

        var items = rows
            .Select(row => new CatalogItemResponse(
                row.ProfileId,
                row.DisplayName,
                row.Niche,
                ParseTopics(row.Topics),
                row.City,
                new CatalogChannelResponse(
                    filter.Platform.ToCode(),
                    row.Handle,
                    PlatformRules.ProfileUrl(filter.Platform, row.Handle),
                    row.Subscribers,
                    row.AverageViews,
                    row.StatsPeriodDays,
                    ParseStatsLevel(row.StatsVerification),
                    row.OwnershipVerified),
                new PriceResponse(
                    filter.Format.ToCode(),
                    MoneyDto.From(Money.Create(row.AmountMinor, Market.GetCurrency())),
                    row.PinHours,
                    row.KeepDays,
                    row.Note),
                row.NextFreeDate,
                new TrustResponse(row.RatingAverage, (int)row.ReviewsCount, (int)row.CompletedDeals),
                Profiles.ProfileMapping.MediaUrl(row.AvatarFileId)))
            .ToList();

        // Общее число приходит в каждой строке (count(*) OVER ()); на пустой странице его нет — считаем ноль.
        var total = rows.Count > 0 ? (int)Math.Min(rows[0].Total, int.MaxValue) : 0;
        return new CatalogPageResponse(items, total, filter.Page, filter.PageSize, filter.Platform.ToCode(), filter.Format.ToCode(), filter.Sort);
    }

    private async Task<IReadOnlyList<FacetValue>> LoadFacetAsync(string column, Platform platform, CancellationToken cancellationToken)
    {
        var (sql, parameters) = CatalogSql.Facet(column, platform.ToString(), Market.Currency, options.Value.FacetLimit);
        var rows = await ReadAsync(
            sql,
            parameters,
            reader => new FacetRow { Value = reader.GetString(0), Count = reader.GetInt32(1) },
            cancellationToken);
        return rows.Select(row => new FacetValue(row.Value, row.Count)).ToList();
    }

    /// <summary>Свой SQL через соединение EF: тот же пул и та же строка подключения, без второго источника данных.</summary>
    private async Task<List<T>> ReadAsync<T>(
        string sql,
        NpgsqlParameter[] parameters,
        Func<DbDataReader, T> map,
        CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        var opened = connection.State != System.Data.ConnectionState.Open;
        if (opened)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddRange(parameters);

            var result = new List<T>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                result.Add(map(reader));
            }

            return result;
        }
        finally
        {
            if (opened)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static CatalogRow ReadCatalogRow(DbDataReader reader) => new()
    {
        ProfileId = reader.GetFieldValue<Guid>(reader.GetOrdinal("ProfileId")),
        DisplayName = reader.GetString(reader.GetOrdinal("DisplayName")),
        Niche = reader.GetString(reader.GetOrdinal("Niche")),
        Topics = reader.GetFieldValue<string[]>(reader.GetOrdinal("Topics")),
        City = RefOrNull<string>(reader, "City"),
        AvatarFileId = ValueOrNull<Guid>(reader, "AvatarFileId"),
        Handle = reader.GetString(reader.GetOrdinal("Handle")),
        Subscribers = reader.GetInt64(reader.GetOrdinal("Subscribers")),
        AverageViews = ValueOrNull<long>(reader, "AverageViews"),
        StatsPeriodDays = ValueOrNull<int>(reader, "StatsPeriodDays"),
        StatsVerification = reader.GetString(reader.GetOrdinal("StatsVerification")),
        OwnershipVerified = reader.GetBoolean(reader.GetOrdinal("OwnershipVerified")),
        AmountMinor = reader.GetInt64(reader.GetOrdinal("AmountMinor")),
        PinHours = ValueOrNull<int>(reader, "PinHours"),
        KeepDays = ValueOrNull<int>(reader, "KeepDays"),
        Note = RefOrNull<string>(reader, "Note"),
        NextFreeDate = ValueOrNull<DateOnly>(reader, "NextFreeDate"),
        RatingAverage = ValueOrNull<decimal>(reader, "RatingAverage"),
        ReviewsCount = reader.GetInt64(reader.GetOrdinal("ReviewsCount")),
        CompletedDeals = reader.GetInt64(reader.GetOrdinal("CompletedDeals")),
        Total = reader.GetInt64(reader.GetOrdinal("Total")),
    };

    private static T? ValueOrNull<T>(DbDataReader reader, string column)
        where T : struct
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<T>(ordinal);
    }

    private static T? RefOrNull<T>(DbDataReader reader, string column)
        where T : class
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<T>(ordinal);
    }

    /// <summary>Неизвестные имена (например, тематику убрали из списка) пропускаем, а не роняем каталог.</summary>
    private static IReadOnlyList<TopicCode> ParseTopics(string[] names) => names
        .Select(name => Enum.TryParse<BloggerTopic>(name, out var topic) && Enum.IsDefined(topic) ? topic : (BloggerTopic?)null)
        .OfType<BloggerTopic>()
        .Select(topic => topic.ToCode())
        .ToList();

    private static StatsLevel ParseStatsLevel(string value) =>
        Enum.TryParse<StatsVerification>(value, out var level) ? (StatsLevel)(int)level : StatsLevel.Declared;
}
