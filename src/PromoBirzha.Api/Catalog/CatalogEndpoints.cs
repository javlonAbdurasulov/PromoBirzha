using PromoBirzha.Api.Http;
using PromoBirzha.Api.Security;
using PromoBirzha.Api.Stats;
using PromoBirzha.Application.Catalog;
using PromoBirzha.Application.Stats;

namespace PromoBirzha.Api.Catalog;

/// <summary>Каталог блогеров. Открыт без входа: заказчик смотрит, прежде чем регистрироваться.</summary>
public static class CatalogEndpoints
{
    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var catalog = app.MapGroup("/api/catalog").WithTags("Catalog").RequireRateLimiting(AuthRateLimiting.Catalog);

        // Параметры перечислены явно, а не [AsParameters]: так их имена в контракте — camelCase, как в остальном API.
        catalog.MapGet("/bloggers", async (
                    string? platform,
                    string? format,
                    string? q,
                    string? topic,
                    string? language,
                    string? city,
                    string? minViews,
                    string? minSubscribers,
                    string? maxPrice,
                    string? freeFrom,
                    string? freeTo,
                    string? verifiedOnly,
                    string? sort,
                    string? page,
                    string? pageSize,
                    HttpContext http,
                    ICatalogService service,
                    IStatsService stats,
                    CancellationToken ct) =>
                {
                    var result = await service.SearchAsync(
                        new CatalogQuery
                        {
                            Platform = platform,
                            Format = format,
                            Q = q,
                            Topic = topic,
                            Language = language,
                            City = city,
                            MinViews = minViews,
                            MinSubscribers = minSubscribers,
                            MaxPrice = maxPrice,
                            FreeFrom = freeFrom,
                            FreeTo = freeTo,
                            VerifiedOnly = verifiedOnly,
                            Sort = sort,
                            Page = page,
                            PageSize = pageSize,
                        },
                        ct);
                    if (result.IsFailure)
                    {
                        return result.ToOk();
                    }

                    // Значки — из снимка статистики; показ в поиске считаем, только если человек страницу видит (ADR 0028).
                    var shown = await stats.WithBadgesAsync(result.Value, ct);
                    if (!StatsEndpoints.IsPrefetch(http))
                    {
                        await stats.RecordCatalogShownAsync(shown, topic, ct);
                    }

                    return (IResult)Results.Ok(shown);
                })
            .WithName("SearchBloggers")
            .WithSummary(
                "Блогеры на одной площадке с ценой выбранного формата: один блогер — одна строка. " +
                "Охват — средние просмотры одной публикации; уровень проверки и период приходят в каждой строке.")
            .Produces<CatalogPageResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        catalog.MapGet("/facets", async (string? platform, ICatalogService service, CancellationToken ct) =>
                (await service.GetFacetsAsync(platform, ct)).ToOk())
            .WithName("GetCatalogFacets")
            .WithSummary("Подсказки для фильтров: самые частые города и тематики на площадке.")
            .Produces<CatalogFacetsResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return app;
    }
}
