using Npgsql;
using PromoBirzha.Domain.Orders;

namespace PromoBirzha.Infrastructure.Stats;

/// <summary>
/// SQL статистики. Перечисления хранятся строкой с именем члена enum ('Completed', 'Declined', 'Telegram', 'Post').
/// Всё считается по заказам и ценам — отдельных таблиц для статистики нет.
/// </summary>
internal static class StatsSql
{
    /// <summary>«Листинг»: у блогера есть цена хоть одного формата в валюте рынка — значит, он в каталоге.</summary>
    private const string Listed = """
        EXISTS (SELECT 1 FROM blogger_channels lc
                  JOIN channel_prices lp ON lp."ChannelId" = lc."Id" AND lp."CurrencyCode" = @currency
                 WHERE lc."ProfileId" = p."Id")
        """;

    public const string Counters = $"""
        SELECT
            (SELECT count(*) FROM blogger_profiles p WHERE {Listed})::int AS "Bloggers",
            (SELECT count(*) FROM orders o WHERE o."Status" = 'Completed')::int AS "Deals",
            (SELECT coalesce(sum(o."PriceMinor" - o."CashMinor"), 0)
               FROM orders o WHERE o."Status" = 'Completed' AND o."Currency" = @currency)::bigint AS "Online"
        """;

    /// <summary>Больше всего завершённых сделок с <c>@since</c>.</summary>
    public const string Leaders = """
        SELECT o."BloggerProfileId" AS "ProfileId", count(*)::int AS "Deals"
        FROM orders o
        WHERE o."Status" = 'Completed' AND o."ClosedAt" >= @since
        GROUP BY o."BloggerProfileId"
        ORDER BY count(*) DESC, o."BloggerProfileId"
        LIMIT @limit
        """;

    /// <summary>
    /// Время ответа на заявки с <c>@since</c>: принял — до принятия, отказал — до отказа.
    /// Заказы из заданий и предложений приняты в момент согласия: ответа блогера на заявку там нет, иначе значок «Быстро отвечает» доставался бы даром.
    /// Заявки, закрытые сайтом («день занят»), и те, на которые блогер не ответил, не считаются ответом.
    /// </summary>
    public static string Responses(bool oneBlogger) => $"""
        SELECT o."BloggerProfileId" AS "ProfileId",
               count(*)::int AS "Answered",
               percentile_cont(0.5) WITHIN GROUP (
                   ORDER BY (extract(epoch FROM coalesce(o."AcceptedAt", o."ClosedAt") - o."CreatedAt") / 60)::double precision
               ) AS "MedianMinutes"
        FROM orders o
        WHERE o."CreatedAt" >= @since
          AND o."TaskId" IS NULL
          AND o."PitchId" IS NULL
          AND (o."AcceptedAt" IS NOT NULL OR (o."Status" = 'Declined' AND o."CloseReason" IS DISTINCT FROM @dayTaken))
          {(oneBlogger ? "AND o.\"BloggerProfileId\" = @profile" : string.Empty)}
        GROUP BY o."BloggerProfileId"
        """;

    /// <summary>Завершённые сделки (всё время) и споры с <c>@disputesSince</c> у блогеров, у которых сделок не меньше <c>@minDeals</c>.</summary>
    public static string Deals(bool oneBlogger) => $"""
        SELECT o."BloggerProfileId" AS "ProfileId",
               count(*) FILTER (WHERE o."Status" = 'Completed')::int AS "Completed",
               count(*) FILTER (WHERE o."DisputedAt" >= @disputesSince)::int AS "Disputes"
        FROM orders o
        {(oneBlogger ? "WHERE o.\"BloggerProfileId\" = @profile" : string.Empty)}
        GROUP BY o."BloggerProfileId"
        HAVING count(*) FILTER (WHERE o."Status" = 'Completed') >= @minDeals
        """;

    /// <summary>Новые в каталоге: анкета создана с <c>@since</c> и есть цена.</summary>
    public const string Newcomers = $"""
        SELECT p."Id" AS "ProfileId", p."CreatedAt"
        FROM blogger_profiles p
        WHERE p."CreatedAt" >= @since AND {Listed}
        ORDER BY p."CreatedAt" DESC, p."Id"
        LIMIT @limit
        """;

    /// <summary>
    /// Цены похожих блогеров: та же площадка и формат, подписчиков от <c>@subscribersFrom</c> до <c>@subscribersTo</c>,
    /// по одной цене на блогера (аккаунт с большим числом подписчиков). Средняя половина: 25-й и 75-й процентили.
    /// </summary>
    public const string PriceHint = """
        SELECT count(*)::int AS "Bloggers",
               percentile_cont(0.25) WITHIN GROUP (ORDER BY s."AmountMinor"::double precision) AS "Low",
               percentile_cont(0.75) WITHIN GROUP (ORDER BY s."AmountMinor"::double precision) AS "High"
        FROM (
            SELECT DISTINCT ON (c."ProfileId") pr."AmountMinor"
            FROM blogger_channels c
            JOIN channel_prices pr ON pr."ChannelId" = c."Id" AND pr."Format" = @format AND pr."CurrencyCode" = @currency
            WHERE c."Platform" = @platform
              AND c."ProfileId" <> @profile
              AND c."Subscribers" BETWEEN @subscribersFrom AND @subscribersTo
            ORDER BY c."ProfileId", c."Subscribers" DESC
        ) s
        """;

    public static NpgsqlParameter[] Parameters(params (string Name, object Value)[] values) =>
        values.Select(value => value.Value switch
        {
            string text => (NpgsqlParameter)new NpgsqlParameter<string>(value.Name, text),
            int number => new NpgsqlParameter<int>(value.Name, number),
            long number => new NpgsqlParameter<long>(value.Name, number),
            Guid id => new NpgsqlParameter<Guid>(value.Name, id),
            DateTimeOffset moment => new NpgsqlParameter<DateTimeOffset>(value.Name, moment),
            _ => throw new ArgumentOutOfRangeException(nameof(values), value.Name),
        }).ToArray();

    public static string DayTaken => Order.DayTakenReason;
}
