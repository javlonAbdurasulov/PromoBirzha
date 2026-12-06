using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using PromoBirzha.Infrastructure.Payments.Providers;

namespace PromoBirzha.Api.Payments;

/// <summary>
/// Адреса, которые вызывают Payme и Click. Без нашей авторизации: подлинность проверяется ключом кассы (Payme)
/// или подписью (Click) внутри. Отвечают всегда HTTP 200 — так требуют обе системы, ошибка передаётся кодом в теле.
/// В OpenAPI не попадают: это не API для фронта.
/// </summary>
public static class ProviderEndpoints
{
    private static readonly JsonSerializerOptions SnakeCase = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public static IEndpointRouteBuilder MapProviderEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/payments").AllowAnonymous().ExcludeFromDescription();

        group.MapPost("/payme", async (HttpContext http, IPaymentCallbacks callbacks, CancellationToken ct) =>
        {
            var body = await ReadLimitedAsync(http.Request, IPaymentCallbacks.PaymeMaxBodyBytes, ct);
            var reply = await callbacks.PaymeAsync(http.Request.Headers.Authorization.ToString(), body, ct);
            return Results.Text(reply.ToJsonString(), "application/json; charset=utf-8", Encoding.UTF8, StatusCodes.Status200OK);
        });

        group.MapPost("/click/prepare", async (HttpContext http, IPaymentCallbacks callbacks, CancellationToken ct) =>
            Results.Json(await callbacks.ClickPrepareAsync(await ReadClickAsync(http.Request, ct), ct), SnakeCase));

        group.MapPost("/click/complete", async (HttpContext http, IPaymentCallbacks callbacks, CancellationToken ct) =>
            Results.Json(await callbacks.ClickCompleteAsync(await ReadClickAsync(http.Request, ct), ct), SnakeCase));

        return app;
    }

    /// <summary>Тело как строка, но не больше <paramref name="limit"/> байт; больше — null.</summary>
    private static async Task<string?> ReadLimitedAsync(HttpRequest request, int limit, CancellationToken cancellationToken)
    {
        if (request.ContentLength > limit)
        {
            return null;
        }

        var buffer = new byte[limit + 1];
        var read = 0;
        while (read < buffer.Length)
        {
            var chunk = await request.Body.ReadAsync(buffer.AsMemory(read), cancellationToken);
            if (chunk == 0)
            {
                break;
            }

            read += chunk;
        }

        return read > limit ? null : Encoding.UTF8.GetString(buffer, 0, read);
    }

    /// <summary>Click шлёт application/x-www-form-urlencoded. Не форма или пустое — все поля null, ответ «-8».</summary>
    private static async Task<ClickRequest> ReadClickAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        IFormCollection form = FormCollection.Empty;
        if (request.HasFormContentType)
        {
            form = await request.ReadFormAsync(new FormOptions { ValueCountLimit = 32, KeyLengthLimit = 64, ValueLengthLimit = 1024 }, cancellationToken);
        }

        string? Field(string name) => form.TryGetValue(name, out var value) ? value.ToString() : null;
        return new ClickRequest(
            Field("click_trans_id"),
            Field("service_id"),
            Field("click_paydoc_id"),
            Field("merchant_trans_id"),
            Field("merchant_prepare_id"),
            Field("amount"),
            Field("action"),
            Field("error"),
            Field("error_note"),
            Field("sign_time"),
            Field("sign_string"));
    }
}
