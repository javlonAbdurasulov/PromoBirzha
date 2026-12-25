using PromoBirzha.Application.Auth;

namespace PromoBirzha.Api.Auth;

/// <summary>
/// Состояние входа через Google, пока человек на его странице. SameSite=Lax, а не Strict: иначе браузер не пришлёт cookie,
/// когда человек возвращается по ссылке с чужого сайта. Путь — только эндпоинты Google, живёт 10 минут.
/// </summary>
public static class GoogleStateCookie
{
    public const string Name = "__Secure-google";

    public static string? Read(HttpRequest request) => request.Cookies[Name];

    public static void Write(HttpResponse response, string value) => response.Cookies.Append(Name, value, Options(TimeSpan.FromMinutes(10)));

    public static void Clear(HttpResponse response) => response.Cookies.Delete(Name, Options(null));

    private static CookieOptions Options(TimeSpan? maxAge) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Lax,
        Path = "/api/auth/google",
        MaxAge = maxAge,
        IsEssential = true,
    };
}

/// <summary>На какую страницу сайта вернуть человека. Вошёл — страница входа сама увидит cookie и отправит дальше.</summary>
public static class GoogleLanding
{
    public static string For(GoogleOutcome outcome)
    {
        var query = new List<string>();
        if (outcome.ReturnTo is { } returnTo)
        {
            query.Add($"returnTo={Uri.EscapeDataString(returnTo)}");
        }

        var page = "/login";
        switch (outcome.Result)
        {
            case GoogleResult.NeedsRegistration:
                page = "/register";
                query.Add("google=new");
                break;
            case GoogleResult.UsePassword:
                query.Add("google=password");
                break;
            case GoogleResult.Cancelled:
                query.Add("google=cancelled");
                break;
            case GoogleResult.Failed:
                query.Add("google=failed");
                break;
        }

        var url = query.Count == 0 ? page : $"{page}?{string.Join('&', query)}";

        // Токен второго шага — после «#»: в журналы серверов и заголовок Referer эта часть адреса не попадает.
        return outcome.Login?.Response.ChallengeToken is { } challenge ? $"{url}#challenge={Uri.EscapeDataString(challenge)}" : url;
    }
}
