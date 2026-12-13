using PromoBirzha.Api.Http;
using PromoBirzha.Api.Security;
using PromoBirzha.Application.Catalog;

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
                    ICatalogService service,
                    CancellationToken ct) =>
                (await service.SearchAsync(
                    new CatalogQuery
                    {
                        Platform = platform,
                        Format = format,
                        Q = q,
                        Topic = topic,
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
                    ct)).ToOk())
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
