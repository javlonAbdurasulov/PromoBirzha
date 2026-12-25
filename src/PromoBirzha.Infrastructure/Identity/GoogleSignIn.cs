using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Auth;

namespace PromoBirzha.Infrastructure.Identity;

/// <summary>
/// Вход через Google (ADR 0042). ClientId и ClientSecret — из Google Auth Platform; секрет — только переменной окружения
/// <c>Google__ClientSecret</c>. Не заданы — кнопки на сайте нет.
/// </summary>
public sealed class GoogleOptions
{
    public const string SectionName = "Google";

    /// <summary>Этот адрес указывают в Google как Authorized redirect URI: адрес сайта + путь.</summary>
    public const string CallbackPath = "/api/auth/google/callback";

    public string ClientId { get; set; } = string.Empty;

    public string ClientSecret { get; set; } = string.Empty;

    public bool Enabled => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}

/// <summary>Кто вошёл, по словам Google.</summary>
public sealed record GoogleIdentity(string Subject, string Email, bool OwnsEmail);

/// <summary>Что помним, пока человек на странице Google.</summary>
public sealed record GoogleState(string State, string Nonce, string Verifier, StartGoogleRequest Request);

/// <summary>Обмен кода от Google на данные о человеке. null — Google отказал или ответ не прошёл проверку.</summary>
public interface IGoogleTokens
{
    Task<GoogleIdentity?> ExchangeAsync(string code, GoogleState state, string redirectUri, CancellationToken cancellationToken);
}

internal sealed partial class GoogleTokens(HttpClient http, IOptions<GoogleOptions> options, TimeProvider time, ILogger<GoogleTokens> logger) : IGoogleTokens
{
    public const string TokenEndpoint = "https://oauth2.googleapis.com/token";

    public async Task<GoogleIdentity?> ExchangeAsync(string code, GoogleState state, string redirectUri, CancellationToken cancellationToken)
    {
        try
        {
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["client_id"] = options.Value.ClientId,
                ["client_secret"] = options.Value.ClientSecret,
                ["redirect_uri"] = redirectUri,
                ["code_verifier"] = state.Verifier,
            });
            using var response = await http.PostAsync(new Uri(TokenEndpoint), form, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                LogRefused(logger, (int)response.StatusCode);
                return null;
            }

            var tokens = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken);
            var identity = GoogleIdToken.Read(tokens?.IdToken, options.Value.ClientId, state.Nonce, time.GetUtcNow());
            if (identity is null)
            {
                LogInvalidToken(logger);
            }

            return identity;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            LogUnavailable(logger, exception);
            return null;
        }
    }

    private sealed record TokenResponse([property: JsonPropertyName("id_token")] string? IdToken);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Google не принял код входа: {StatusCode}")]
    private static partial void LogRefused(ILogger logger, int statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ответ Google не прошёл проверку")]
    private static partial void LogInvalidToken(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Google недоступен")]
    private static partial void LogUnavailable(ILogger logger, Exception exception);
}

/// <summary>
/// Разбор ID-токена. Подпись не проверяем: токен пришёл не из браузера, а прямым ответом Google по TLS на запрос с нашим
/// секретом (OpenID Connect Core, 3.1.3.7, п. 6). Остальное проверяем: кто выдал, кому, срок и nonce этого входа.
/// </summary>
internal static class GoogleIdToken
{
    public static GoogleIdentity? Read(string? token, string clientId, string nonce, DateTimeOffset now)
    {
        var parts = token?.Split('.');
        if (parts is not { Length: 3 })
        {
            return null;
        }

        try
        {
            using var json = JsonDocument.Parse(WebEncoders.Base64UrlDecode(parts[1]));
            var claims = json.RootElement;
            var issuer = Text(claims, "iss");
            var email = AuthValidation.NormalizeEmail(Text(claims, "email"));
            var subject = Text(claims, "sub");
            if (issuer is not ("https://accounts.google.com" or "accounts.google.com")
                || Text(claims, "aud") != clientId
                || !Same(Text(claims, "nonce"), nonce)
                || !claims.TryGetProperty("exp", out var exp) || !exp.TryGetInt64(out var seconds) || DateTimeOffset.FromUnixTimeSeconds(seconds) <= now
                || string.IsNullOrEmpty(subject)
                || !AuthValidation.IsValidEmail(email))
            {
                return null;
            }

            // Google отвечает за почту, только если сам её обслуживает: Gmail или домен организации (hd). Чужой адрес
            // (mail.ru) он проверял один раз при создании аккаунта — с тех пор хозяин ящика мог смениться.
            var verified = claims.TryGetProperty("email_verified", out var flag) && flag.ValueKind == JsonValueKind.True;
            var owns = verified && (email.EndsWith("@gmail.com", StringComparison.Ordinal) || !string.IsNullOrEmpty(Text(claims, "hd")));
            return new GoogleIdentity(subject, email, owns);
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    public static bool Same(string? left, string? right) =>
        !string.IsNullOrEmpty(left) && !string.IsNullOrEmpty(right)
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(left), Encoding.UTF8.GetBytes(right));

    private static string? Text(JsonElement claims, string name) =>
        claims.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

/// <summary>Запечатывает состояние входа в cookie: подделать или прочитать его нельзя, живёт 10 минут.</summary>
public sealed class GoogleStateProtector(IDataProtectionProvider provider)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly ITimeLimitedDataProtector _protector = provider.CreateProtector("PromoBirzha.Auth.Google.v1").ToTimeLimitedDataProtector();

    public string Seal(GoogleState state) => _protector.Protect(JsonSerializer.Serialize(state), Lifetime);

    public GoogleState? Open(string? sealedState)
    {
        if (string.IsNullOrEmpty(sealedState))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<GoogleState>(_protector.Unprotect(sealedState));
        }
        catch (Exception exception) when (exception is CryptographicException or JsonException or FormatException)
        {
            return null;
        }
    }
}
