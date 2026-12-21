using System.Text;
using Npgsql;
using PromoBirzha.Application.Catalog;

namespace PromoBirzha.Infrastructure.Catalog;

/// <summary>Строка выборки каталога: столбцы SQL ниже, по именам.</summary>
internal sealed class CatalogRow
{
    public Guid ProfileId { get; init; }

    public string DisplayName { get; init; } = string.Empty;

    public string Niche { get; init; } = string.Empty;

    public string[] Topics { get; init; } = [];

    public string? City { get; init; }

    public Guid? AvatarFileId { get; init; }

    public string Handle { get; init; } = string.Empty;

    public long Subscribers { get; init; }

    public long? AverageViews { get; init; }

    public int? StatsPeriodDays { get; init; }

    public string StatsVerification { get; init; } = string.Empty;

    public bool OwnershipVerified { get; init; }

    public long AmountMinor { get; init; }

    public int? PinHours { get; init; }

    public int? KeepDays { get; init; }

    public string? Note { get; init; }

    public DateOnly? NextFreeDate { get; init; }

    public decimal? RatingAverage { get; init; }

    public long ReviewsCount { get; init; }

    public long CompletedDeals { get; init; }

    public long Total { get; init; }
}

internal sealed class FacetRow
{
    public string Value { get; init; } = string.Empty;

    public int Count { get; init; }
}

/// <summary>
/// SQL каталога. Пишем руками, а не LINQ: нужны DISTINCT ON (один блогер — одна строка),
/// подзапрос ближайшей свободной даты и поиск по триграммам — так план запроса виден и предсказуем.
/// Ввод человека попадает в запрос только параметрами.
/// </summary>
internal static class CatalogSql
{
    // Перечисления хранятся строкой с именем члена enum (HasConversion<string>), отсюда 'Verified', 'Deals'.
    private const string StatsRank =
        "CASE \"StatsVerification\" WHEN 'Deals' THEN 4 WHEN 'Verified' THEN 3 WHEN 'Screenshots' THEN 2 ELSE 1 END";

    public static (string Sql, NpgsqlParameter[] Parameters) Search(CatalogFilter filter, string currency, DateOnly today)
    {
        var parameters = BaseParameters(filter, currency, today);
        parameters.Add(new NpgsqlParameter<int>("limit", filter.PageSize));
        parameters.Add(new NpgsqlParameter<int>("offset", filter.Offset));

        var sql = $"""
            {Candidates(filter, parameters)}
            SELECT *, count(*) OVER () AS "Total"
            FROM candidates
            ORDER BY {OrderBy(filter.Sort)}
            LIMIT @limit OFFSET @offset
            """;

        return (sql, parameters.ToArray());
    }

    /// <summary>
    /// Место блогера в той же выборке и том же порядке, что видит заказчик (ADR 0028). Нет строки — блогера в выборке нет.
    /// Столбцы: Place (с 1), Total.
    /// </summary>
    public static (string Sql, NpgsqlParameter[] Parameters) Place(CatalogFilter filter, string currency, DateOnly today, Guid profileId)
    {
        var parameters = BaseParameters(filter, currency, today);
        parameters.Add(new NpgsqlParameter<Guid>("me", profileId));

        var sql = $"""
            {Candidates(filter, parameters)},
            ranked AS (
                SELECT "ProfileId",
                       row_number() OVER (ORDER BY {OrderBy(filter.Sort)})::int AS "Place",
                       count(*) OVER ()::int AS "Total"
                FROM candidates
            )
            SELECT "Place", "Total" FROM ranked WHERE "ProfileId" = @me
            """;

        return (sql, parameters.ToArray());
    }

    private static List<NpgsqlParameter> BaseParameters(CatalogFilter filter, string currency, DateOnly today) =>
    [
        new NpgsqlParameter<string>("platform", filter.Platform.ToString()),
        new NpgsqlParameter<string>("format", filter.Format.ToString()),
        new NpgsqlParameter<string>("currency", currency),
        new NpgsqlParameter<DateOnly>("today", today),
    ];

    /// <summary>«WITH candidates AS (…)»: один блогер — одна строка с ценой формата, охватом, доверием и ближайшей датой.</summary>
    private static string Candidates(CatalogFilter filter, List<NpgsqlParameter> parameters)
    {
        var where = new StringBuilder();
        AppendFilters(filter, where, parameters);

        return $"""
            WITH candidates AS (
                SELECT DISTINCT ON (p."Id")
                    p."Id" AS "ProfileId",
                    p."DisplayName",
                    p."Niche",
                    p."Topics",
                    p."City",
                    p."AvatarFileId",
                    c."Handle",
                    c."Subscribers",
                    c."AverageViews",
                    c."StatsPeriodDays",
                    c."StatsVerification",
                    c."OwnershipStatus" = 'Verified' AS "OwnershipVerified",
                    pr."AmountMinor",
                    pr."PinHours",
                    pr."KeepDays",
                    pr."Note",
                    (SELECT min(greatest(a."From", @today))
                       FROM availability_intervals a
                      WHERE a."ChannelId" = c."Id" AND a."To" >= @today) AS "NextFreeDate",
                    (SELECT round(avg(r."Rating")::numeric, 1)
                       FROM reviews r
                      WHERE r."TargetProfileId" = p."Id" AND r."Side" = 'Company') AS "RatingAverage",
                    (SELECT count(*)
                       FROM reviews r
                      WHERE r."TargetProfileId" = p."Id" AND r."Side" = 'Company') AS "ReviewsCount",
                    (SELECT count(*)
                       FROM orders o
                      WHERE o."BloggerProfileId" = p."Id" AND o."Status" = 'Completed') AS "CompletedDeals"
                FROM blogger_channels c
                JOIN blogger_profiles p ON p."Id" = c."ProfileId"
                JOIN channel_prices pr ON pr."ChannelId" = c."Id" AND pr."Format" = @format AND pr."CurrencyCode" = @currency
                WHERE c."Platform" = @platform{where}
                ORDER BY p."Id", c."OwnershipStatus" = 'Verified' DESC, c."AverageViews" DESC NULLS LAST, c."Id"
            )
            """;
    }

    /// <summary>Города или тематики блогеров, у которых на площадке есть хоть одна цена. Регистр не различаем.</summary>
    public static (string Sql, NpgsqlParameter[] Parameters) Facet(string column, string platform, string currency, int limit)
    {
        if (column is not ("City" or "Niche"))
        {
            throw new ArgumentOutOfRangeException(nameof(column));
        }

        var sql = $"""
            SELECT min(listed."{column}") AS "Value", count(*)::int AS "Count"
            FROM (
                SELECT DISTINCT p."Id", btrim(p."{column}") AS "{column}"
                FROM blogger_channels c
                JOIN blogger_profiles p ON p."Id" = c."ProfileId"
                WHERE c."Platform" = @platform
                  AND EXISTS (SELECT 1 FROM channel_prices pr WHERE pr."ChannelId" = c."Id" AND pr."CurrencyCode" = @currency)
            ) listed
            WHERE listed."{column}" IS NOT NULL AND listed."{column}" <> ''
            GROUP BY lower(listed."{column}")
            ORDER BY count(*) DESC, min(listed."{column}")
            LIMIT @limit
            """;

        NpgsqlParameter[] parameters =
        [
            new NpgsqlParameter<string>("platform", platform),
            new NpgsqlParameter<string>("currency", currency),
            new NpgsqlParameter<int>("limit", limit),
        ];
        return (sql, parameters);
    }

    private static void AppendFilters(CatalogFilter filter, StringBuilder where, List<NpgsqlParameter> parameters)
    {
        if (filter.Search is { } search)
        {
            // ILIKE с триграммным индексом (pg_trgm). Спецсимволы шаблона экранируем: «50%» ищется буквально.
            parameters.Add(new NpgsqlParameter<string>("search", "%" + EscapeLike(search) + "%"));
            where.Append("""

                      AND (p."DisplayName" ILIKE @search OR p."Niche" ILIKE @search OR c."Handle" ILIKE @search)
                """);
        }

        if (filter.Topic is { } topic)
        {
            // Имя члена enum, как его хранит EF. Столбец — character varying(16)[], массив справа того же типа:
            // @> сравнивает только одинаковые массивы и так использует GIN-индекс ix_blogger_profiles_topics.
            parameters.Add(new NpgsqlParameter<string>("topic", topic.ToString()));
            where.Append("""

                      AND p."Topics" @> ARRAY[@topic]::character varying(16)[]
                """);
        }

        if (filter.Language is { } language)
        {
            // Как тематика: массив character varying(16)[] и GIN-индекс ix_blogger_profiles_languages (ADR 0029).
            parameters.Add(new NpgsqlParameter<string>("language", language.ToString()));
            where.Append("""

                      AND p."Languages" @> ARRAY[@language]::character varying(16)[]
                """);
        }

        if (filter.City is { } city)
        {
            parameters.Add(new NpgsqlParameter<string>("city", city));
            where.Append("""

                      AND lower(p."City") = lower(@city)
                """);
        }

        if (filter.MinViews is { } minViews)
        {
            parameters.Add(new NpgsqlParameter<long>("minViews", minViews));
            where.Append("""

                      AND c."AverageViews" >= @minViews
                """);
        }

        if (filter.MinSubscribers is { } minSubscribers)
        {
            parameters.Add(new NpgsqlParameter<long>("minSubscribers", minSubscribers));
            where.Append("""

                      AND c."Subscribers" >= @minSubscribers
                """);
        }

        if (filter.MaxPriceMinor is { } maxPrice)
        {
            parameters.Add(new NpgsqlParameter<long>("maxPrice", maxPrice));
            where.Append("""

                      AND pr."AmountMinor" <= @maxPrice
                """);
        }

        if (filter.VerifiedOnly)
        {
            where.Append("""

                      AND c."OwnershipStatus" = 'Verified'
                """);
        }

        if (filter is { FreeFrom: { } from, FreeTo: { } to })
        {
            parameters.Add(new NpgsqlParameter<DateOnly>("freeFrom", from));
            parameters.Add(new NpgsqlParameter<DateOnly>("freeTo", to));
            where.Append("""

                      AND EXISTS (SELECT 1 FROM availability_intervals f
                                   WHERE f."ChannelId" = c."Id" AND f."From" <= @freeTo AND f."To" >= @freeFrom)
                """);
        }
    }

    private static string OrderBy(CatalogSort sort) => sort switch
    {
        CatalogSort.PriceAsc => "\"AmountMinor\", \"ProfileId\"",
        CatalogSort.ViewsDesc => "\"AverageViews\" DESC NULLS LAST, \"ProfileId\"",
        CatalogSort.SubscribersDesc => "\"Subscribers\" DESC, \"ProfileId\"",
        _ => $"\"OwnershipVerified\" DESC, \"CompletedDeals\" DESC, {StatsRank} DESC, \"AverageViews\" DESC NULLS LAST, \"Subscribers\" DESC, \"ProfileId\"",
    };

    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\", StringComparison.Ordinal)
            .Replace("%", @"\%", StringComparison.Ordinal)
            .Replace("_", @"\_", StringComparison.Ordinal);
}
