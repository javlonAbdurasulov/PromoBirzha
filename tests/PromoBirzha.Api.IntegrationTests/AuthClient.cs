using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using PromoBirzha.Application.Abstractions;

namespace PromoBirzha.Api.IntegrationTests;

internal sealed record MeBody(Guid Id, string Email, string Role, bool EmailConfirmed, bool TwoFactorEnabled);

internal sealed record SessionBody(string AccessToken, int AccessTokenExpiresIn, MeBody User);

internal sealed record LoginBody(bool TwoFactorRequired, string? ChallengeToken, SessionBody? Session);

internal sealed record SessionItem(Guid Id, DateTime CreatedAt, DateTime LastSeenAt, string? UserAgent, string? IpAddress, bool Current);

internal sealed record ProblemBody(int Status, string Title, string Code, Dictionary<string, string[]>? Errors, string TraceId);

internal sealed record LoggedIn(string AccessToken, string RefreshToken, MeBody User);

/// <summary>Шаги входа для тестов: регистрация, подтверждение почты из письма, вход, refresh.</summary>
internal sealed partial class AuthClient(ApiFactory factory)
{
    public const string Password = "correct-horse-battery";
    public const string LegalVersion = "2026-12-01";
    public const string CookieName = "__Secure-refresh";
    public const string CsrfHeader = "X-CSRF-Protection";

    private readonly ApiFactory _factory = factory;

    public HttpClient Http { get; } = factory.CreateClient(new() { AllowAutoRedirect = false, HandleCookies = false });

    public static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    public Task<HttpResponseMessage> RegisterAsync(string email, string password = Password, string accountType = "blogger") =>
        Http.PostAsJsonAsync("/api/auth/register", new
        {
            email,
            password,
            accountType,
            acceptedTermsVersion = LegalVersion,
            acceptedPrivacyVersion = LegalVersion,
        });

    public async Task<string> RegisterConfirmedAsync(string? email = null, string accountType = "blogger")
    {
        email ??= NewEmail();
        var register = await RegisterAsync(email, accountType: accountType);
        Assert.Equal(HttpStatusCode.Accepted, register.StatusCode);

        var confirm = await Http.PostAsJsonAsync("/api/auth/confirm-email", new { token = LastToken(email, "confirm-email") });
        Assert.Equal(HttpStatusCode.NoContent, confirm.StatusCode);
        return email;
    }

    public Task<HttpResponseMessage> PostLoginAsync(string email, string password = Password) =>
        Http.PostAsJsonAsync("/api/auth/login", new { email, password });

    public async Task<LoggedIn> LoginAsync(string email, string password = Password)
    {
        var response = await PostLoginAsync(email, password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadSessionAsync(response);
    }

    public static async Task<LoggedIn> ReadSessionAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<LoginBody>();
        Assert.NotNull(body);
        Assert.NotNull(body.Session);
        var refresh = ReadRefreshCookie(response);
        Assert.False(string.IsNullOrEmpty(refresh), "В ответе нет refresh-cookie.");
        return new LoggedIn(body.Session.AccessToken, refresh!, body.Session.User);
    }

    public Task<HttpResponseMessage> RefreshAsync(string refreshToken, bool withCsrfHeader = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        request.Headers.Add("Cookie", $"{CookieName}={refreshToken}");
        if (withCsrfHeader)
        {
            request.Headers.Add(CsrfHeader, "1");
        }

        return Http.SendAsync(request);
    }

    public Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string accessToken, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return Http.SendAsync(request);
    }

    /// <summary>Значение refresh-cookie из Set-Cookie; пустая строка — cookie удалена.</summary>
    public static string? ReadRefreshCookie(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            return null;
        }

        foreach (var value in values)
        {
            if (value.StartsWith(CookieName + "=", StringComparison.Ordinal))
            {
                var end = value.IndexOf(';', StringComparison.Ordinal);
                return value[(CookieName.Length + 1)..(end < 0 ? value.Length : end)];
            }
        }

        return null;
    }

    public static string? RefreshCookieHeader(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.FirstOrDefault(v => v.StartsWith(CookieName + "=", StringComparison.Ordinal))
            : null;

    public static async Task<ProblemBody> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemBody>();
        Assert.NotNull(problem);
        return problem;
    }

    /// <summary>Токен из последнего письма со ссылкой на <paramref name="path"/>.</summary>
    public string LastToken(string email, string path)
    {
        // С настоящей очередью (CaptureOutbox = false) письмо приходит не сразу — ждём до 20 секунд.
        var deadline = DateTime.UtcNow.AddSeconds(_factory.CaptureOutbox ? 0 : 20);
        EmailMessage? message;
        while ((message = _factory.Emails.To(email).Concat(_factory.Sent.To(email))
                   .LastOrDefault(m => m.Body.Contains($"/{path}#token=", StringComparison.Ordinal))) is null
               && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(100);
        }

        Assert.NotNull(message);
        return TokenRegex().Match(message.Body).Groups[1].Value;
    }

    [GeneratedRegex(@"#token=([A-Za-z0-9_-]+)")]
    private static partial Regex TokenRegex();
}
