namespace PromoBirzha.Api.Auth;

/// <summary>
/// Refresh-токен живёт только в cookie: HttpOnly (не читается из JavaScript, XSS его не унесёт),
/// Secure, SameSite=Strict и Path=/api/auth — браузер отправляет его только на эндпоинты входа.
/// Префикс __Secure- запрещает браузеру принять такую cookie без флага Secure.
/// </summary>
public static class RefreshCookie
{
    public const string Name = "__Secure-refresh";
    public const string Path = "/api/auth";

    public static string? Read(HttpRequest request) => request.Cookies[Name];

    public static void Write(HttpResponse response, string token, DateTimeOffset expiresAt) =>
        response.Cookies.Append(Name, token, CreateOptions(expiresAt));

    public static void Clear(HttpResponse response) => response.Cookies.Delete(Name, CreateOptions(expiresAt: null));

    private static CookieOptions CreateOptions(DateTimeOffset? expiresAt) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = Path,
        Expires = expiresAt,
        IsEssential = true,
    };
}
