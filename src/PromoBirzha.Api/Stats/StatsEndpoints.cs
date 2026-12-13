using PromoBirzha.Api.Auth;
using PromoBirzha.Api.Http;
using PromoBirzha.Api.Security;
using PromoBirzha.Application.Stats;
using PromoBirzha.Infrastructure.Identity;

namespace PromoBirzha.Api.Stats;

/// <summary>Статистика и мотивация (ADR 0028): подборки главной, кабинет блогера, просмотры профиля.</summary>
public static class StatsEndpoints
{
    /// <summary>
    /// Запрос загружает данные заранее (наведение, следующая страница) — человек их ещё не видел.
    /// Такие запросы не считаются показами в поиске. Ставит фронт.
    /// </summary>
    public const string PrefetchHeader = "X-Prefetch";

    public static IEndpointRouteBuilder MapStatsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/stats/home", async (IStatsService stats, CancellationToken ct) => Results.Ok(await stats.GetHomeAsync(ct)))
            .WithTags("Stats")
            .WithName("GetHomeStats")
            .WithSummary("Цифры площадки и подборки для главной: лидеры за 30 дней, быстро отвечают, новые, частые тематики. Пересчёт раз в час.")
            .RequireRateLimiting(AuthRateLimiting.Catalog)
            .Produces<HomeStatsResponse>()
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        app.MapPost("/api/bloggers/{profileId:guid}/views", async (Guid profileId, HttpContext http, IStatsService stats, CancellationToken ct) =>
                (await stats.RecordProfileViewAsync(profileId, ViewerId(http), Visitor(http), ct)).ToNoContent())
            .WithTags("Stats")
            .WithName("RecordProfileView")
            .WithSummary("Профиль открыли. Один посетитель за день считается один раз, свой профиль — не считается.")
            .RequireRateLimiting(AuthRateLimiting.Catalog)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        app.MapGet("/api/blogger/insights", async (HttpContext http, IStatsService stats, CancellationToken ct) =>
                (await stats.GetInsightsAsync(http.User.GetUserId(), ct)).ToOk())
            .WithTags("Stats")
            .WithName("GetBloggerInsights")
            .WithSummary("Кабинет блогера: посетители профиля и показы в поиске за 7 дней, место в каталоге, значки, уровень, цены у похожих.")
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .Produces<BloggerInsightsResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    public static bool IsPrefetch(HttpContext http) => http.Request.Headers.ContainsKey(PrefetchHeader);

    /// <summary>Кто смотрит, если вошёл (токен уже проверен middleware аутентификации). Без входа — null.</summary>
    private static Guid? ViewerId(HttpContext http) =>
        Guid.TryParse(http.User.FindFirst(AccessTokenIssuer.SubjectClaim)?.Value, out var id) ? id : null;

    /// <summary>Посетитель без входа — адрес и браузер. В Redis попадает только хэш.</summary>
    private static string Visitor(HttpContext http) =>
        $"{http.Connection.RemoteIpAddress}|{http.Request.Headers.UserAgent}";
}
