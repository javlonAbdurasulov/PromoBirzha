using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Api.Http;

/// <summary>
/// Ошибка в формате ProblemDetails (RFC 9457) с машинным <c>code</c>, ошибками полей <c>errors</c>
/// и <c>traceId</c> (его добавляет общая настройка в Program.cs). 429 несёт заголовок Retry-After.
/// </summary>
public sealed class ProblemResult(
    int statusCode,
    string title,
    string code,
    IReadOnlyDictionary<string, string[]>? errors = null,
    TimeSpan? retryAfter = null) : IResult
{
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        httpContext.Response.StatusCode = statusCode;
        if (retryAfter is { } delay)
        {
            var seconds = Math.Max(1, (int)Math.Ceiling(delay.TotalSeconds));
            httpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        }

        var problem = new ProblemDetails { Status = statusCode, Title = title };
        problem.Extensions["code"] = code;
        if (errors is not null)
        {
            problem.Extensions["errors"] = errors;
        }

        var writer = httpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
        var written = await writer.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem });
        if (!written)
        {
            await httpContext.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json");
        }
    }

    public static ProblemResult From(Error error) => new(
        StatusCodeFor(error.Type),
        error.Message,
        error.Code,
        error.FieldErrors,
        error.RetryAfter);

    public static int StatusCodeFor(ErrorType type) => type switch
    {
        ErrorType.Validation => StatusCodes.Status400BadRequest,
        ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
        ErrorType.Forbidden => StatusCodes.Status403Forbidden,
        ErrorType.NotFound => StatusCodes.Status404NotFound,
        ErrorType.Conflict => StatusCodes.Status409Conflict,
        ErrorType.TooManyRequests => StatusCodes.Status429TooManyRequests,
        _ => StatusCodes.Status400BadRequest,
    };
}

public static class ResultHttpExtensions
{
    public static IResult ToNoContent(this Result result) =>
        result.IsSuccess ? Results.NoContent() : ProblemResult.From(result.Error);

    /// <summary>202 без тела: «приняли, письмо уйдёт, если почта зарегистрирована».</summary>
    public static IResult ToAccepted(this Result result) =>
        result.IsSuccess ? Results.StatusCode(StatusCodes.Status202Accepted) : ProblemResult.From(result.Error);

    public static IResult ToOk<T>(this Result<T> result) =>
        result.IsSuccess ? Results.Ok(result.Value) : ProblemResult.From(result.Error);
}
