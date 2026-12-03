using PromoBirzha.Api.Http;

namespace PromoBirzha.Api.Auth;

/// <summary>
/// Эндпоинты, которые работают по cookie (refresh, logout), требуют заголовок X-CSRF-Protection.
/// Чужой сайт не может добавить свой заголовок к запросу без preflight-проверки CORS,
/// а CORS разрешён только для нашего фронта. Вместе с SameSite=Strict — две независимые защиты.
/// </summary>
public static class CsrfProtection
{
    public const string HeaderName = "X-CSRF-Protection";

    public static TBuilder RequireCsrfHeader<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
            context.HttpContext.Request.Headers.ContainsKey(HeaderName)
                ? await next(context)
                : new ProblemResult(
                    StatusCodes.Status403Forbidden,
                    $"Запрос без заголовка {HeaderName} отклонён.",
                    "csrf.header_missing"));
}
