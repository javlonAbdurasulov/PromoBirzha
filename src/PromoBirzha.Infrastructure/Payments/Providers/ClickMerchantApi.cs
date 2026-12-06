using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace PromoBirzha.Infrastructure.Payments.Providers;

/// <summary>Позиция чека для Click (поля — как в документации Click Merchant API).</summary>
public sealed record ClickFiscalItem(
    [property: JsonPropertyName("Name")] string Name,
    [property: JsonPropertyName("SPIC")] string Spic,
    [property: JsonPropertyName("Units")] long? Units,
    [property: JsonPropertyName("PackageCode")] string PackageCode,
    [property: JsonPropertyName("Price")] long Price,
    [property: JsonPropertyName("Amount")] int Amount,
    [property: JsonPropertyName("VAT")] long Vat,
    [property: JsonPropertyName("VATPercent")] int VatPercent,
    [property: JsonPropertyName("CommissionInfo")] ClickCommissionInfo? CommissionInfo);

public sealed record ClickCommissionInfo([property: JsonPropertyName("TIN")] string Tin);

/// <summary>Ответ Click: error_code 0 — успех.</summary>
public sealed record ClickApiResult(int ErrorCode, string? ErrorNote);

/// <summary>Регистрация чека через Click Merchant API (https://docs.click.uz/en/?p=554). Подменяется в тестах.</summary>
public interface IClickMerchantApi
{
    /// <summary>Отправить позиции чека по оплате. Суммы — в тийинах.</summary>
    Task<ClickApiResult> SubmitItemsAsync(long paymentId, IReadOnlyList<ClickFiscalItem> items, long receivedCard, CancellationToken cancellationToken);

    /// <summary>Ссылка на зарегистрированный чек; null — чек ещё не зарегистрирован.</summary>
    Task<string?> GetQrCodeUrlAsync(long paymentId, CancellationToken cancellationToken);
}

internal sealed class ClickMerchantApi(HttpClient http, IOptions<ClickOptions> options, TimeProvider time) : IClickMerchantApi
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task<ClickApiResult> SubmitItemsAsync(
        long paymentId,
        IReadOnlyList<ClickFiscalItem> items,
        long receivedCard,
        CancellationToken cancellationToken)
    {
        var body = new Dictionary<string, object>
        {
            ["service_id"] = options.Value.ServiceId,
            ["payment_id"] = paymentId,
            ["items"] = items,
            ["received_ecash"] = 0,
            ["received_cash"] = 0,
            ["received_card"] = receivedCard,
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "payment/ofd_data/submit_items")
        {
            Content = JsonContent.Create(body, options: Json),
        };
        Authorize(request);
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        var root = document.RootElement;
        var code = root.TryGetProperty("error_code", out var codeElement) && codeElement.TryGetInt32(out var parsed) ? parsed : -1;
        var note = root.TryGetProperty("error_note", out var noteElement) ? noteElement.ToString() : null;
        return new ClickApiResult(code, note);
    }

    public async Task<string?> GetQrCodeUrlAsync(long paymentId, CancellationToken cancellationToken)
    {
        var path = string.Create(CultureInfo.InvariantCulture, $"payment/ofd_data/{options.Value.ServiceId}/{paymentId}");
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        Authorize(request);
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        return document.RootElement.TryGetProperty("qrCodeURL", out var qr) && qr.ValueKind == JsonValueKind.String
            ? qr.GetString()
            : null;
    }

    /// <summary>Auth: merchant_user_id:sha1(timestamp + secret_key):timestamp.</summary>
    internal static string AuthHeader(long merchantUserId, string secretKey, long timestamp)
    {
        var stamp = timestamp.ToString(CultureInfo.InvariantCulture);
        var digest = Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(stamp + secretKey)));
        return string.Create(CultureInfo.InvariantCulture, $"{merchantUserId}:{digest}:{stamp}");
    }

    private void Authorize(HttpRequestMessage request)
    {
        var settings = options.Value;
        request.Headers.TryAddWithoutValidation(
            "Auth",
            AuthHeader(settings.MerchantUserId, settings.SecretKey, time.GetUtcNow().ToUnixTimeSeconds()));
        request.Headers.Accept.ParseAdd("application/json");
    }
}
