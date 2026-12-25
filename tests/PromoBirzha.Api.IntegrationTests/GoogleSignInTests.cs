using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PromoBirzha.Infrastructure.Identity;
using PromoBirzha.Infrastructure.Persistence;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Вход и регистрация через Google (ADR 0042). Google подменён на <see cref="FakeGoogle"/>. Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class GoogleSignInTests(PostgresFixture postgres)
{
    private const string StateCookie = "__Secure-google";

    private static string Gmail() => $"user-{Guid.NewGuid():N}@gmail.com";

    private static object Registration(string accountType = "company") => new
    {
        accountType,
        acceptedTermsVersion = AuthClient.LegalVersion,
        acceptedPrivacyVersion = AuthClient.LegalVersion,
    };

    private static async Task<HttpResponseMessage> StartAsync(AuthClient client, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/google/start") { Content = JsonContent.Create(body) };
        request.Headers.Add(AuthClient.CsrfHeader, "1");
        return await client.Http.SendAsync(request);
    }

    private static string CookieOf(HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie").Single(v => v.StartsWith(StateCookie + "=", StringComparison.Ordinal)).Split(';')[0];

    private static async Task<HttpResponseMessage> ReturnAsync(AuthClient client, HttpResponseMessage started, string query, string? state = null)
    {
        var url = new Uri(JsonSerializer.Deserialize<JsonElement>(await started.Content.ReadAsStringAsync()).GetProperty("url").GetString()!);
        state ??= QueryHelpers.ParseQuery(url.Query)["state"].ToString();
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/auth/google/callback?state={Uri.EscapeDataString(state)}&{query}");
        request.Headers.Add("Cookie", CookieOf(started));
        return await client.Http.SendAsync(request);
    }

    /// <summary>Весь путь: кнопка на сайте → Google → возвращение.</summary>
    private static async Task<HttpResponseMessage> SignInAsync(ApiFactory api, AuthClient client, GoogleIdentity who, object? body = null)
    {
        var code = Guid.NewGuid().ToString("N");
        api.Google.People[code] = who;
        return await ReturnAsync(client, await StartAsync(client, body ?? new { }), $"code={code}");
    }

    private static async Task<SessionBody> MeAsync(AuthClient client, HttpResponseMessage landed)
    {
        var refresh = await client.RefreshAsync(AuthClient.ReadRefreshCookie(landed)!);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        return (await refresh.Content.ReadFromJsonAsync<SessionBody>())!;
    }

    [Fact]
    public async Task New_company_registers_and_then_signs_in_with_one_button()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var who = new GoogleIdentity(Guid.NewGuid().ToString("N"), Gmail(), OwnsEmail: true);

        // Со страницы входа: аккаунта нет, роль и согласия ещё не выбраны — ничего не создаём.
        var unknown = await SignInAsync(api, client, who, new { returnTo = "/catalog" });
        Assert.Equal("/register?returnTo=%2Fcatalog&google=new", unknown.Headers.Location!.OriginalString);
        Assert.Null(AuthClient.ReadRefreshCookie(unknown));

        var registered = await SignInAsync(api, client, who, Registration());
        Assert.Equal(HttpStatusCode.Redirect, registered.StatusCode);
        Assert.Equal("/login", registered.Headers.Location!.OriginalString);
        var me = await MeAsync(client, registered);
        Assert.Equal(("company", true), (me.User.Role, me.User.EmailConfirmed));

        // Второй вход — тот же аккаунт, даже если почта в Google сменилась.
        var again = await MeAsync(client, await SignInAsync(api, client, who with { Email = Gmail() }));
        Assert.Equal(me.User.Id, again.User.Id);

        // Пароля нет: сменить почту нельзя, а задать пароль — можно по письму.
        var change = await client.SendAsync(HttpMethod.Post, "/api/auth/change-email", again.AccessToken, new { password = "x", newEmail = Gmail() });
        Assert.Equal("auth.password_not_set", (await AuthClient.ReadProblemAsync(change)).Code);
        await client.Http.PostAsJsonAsync("/api/auth/forgot-password", new { email = who.Email });
        var reset = await client.Http.PostAsJsonAsync("/api/auth/reset-password", new { token = client.LastToken(who.Email, "reset-password"), newPassword = AuthClient.Password });
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        await client.LoginAsync(who.Email);

        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(2, await db.UserConsents.CountAsync(c => c.UserId == me.User.Id));
        Assert.True((await db.Users.SingleAsync(u => u.Id == me.User.Id)).HasPassword);
    }

    [Fact]
    public async Task Existing_account_is_linked_only_when_google_owns_the_email()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = await client.RegisterConfirmedAsync(Gmail());
        var mine = (await client.LoginAsync(email)).User.Id;

        // Почту в этом аккаунте Google никто не подтверждает — чужим аккаунтом так не завладеть.
        var stranger = await SignInAsync(api, client, new GoogleIdentity(Guid.NewGuid().ToString("N"), email, OwnsEmail: false));
        Assert.Equal("/login?google=password", stranger.Headers.Location!.OriginalString);

        var owner = new GoogleIdentity(Guid.NewGuid().ToString("N"), email, OwnsEmail: true);
        Assert.Equal(mine, (await MeAsync(client, await SignInAsync(api, client, owner))).User.Id);
        Assert.Contains(api.Emails.To(email), m => m.Subject.Contains("Google", StringComparison.Ordinal));
        await client.LoginAsync(email);

        // Тот же адрес, но другой аккаунт Google.
        var other = await SignInAsync(api, client, owner with { Subject = Guid.NewGuid().ToString("N") });
        Assert.Equal("/login?google=password", other.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Unconfirmed_account_goes_to_the_real_owner_without_the_old_password()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = Gmail();
        await client.RegisterAsync(email, accountType: "blogger");
        var link = client.LastToken(email, "confirm-email");

        var landed = await SignInAsync(api, client, new GoogleIdentity(Guid.NewGuid().ToString("N"), email, OwnsEmail: true), Registration());
        Assert.Equal("company", (await MeAsync(client, landed)).User.Role);

        // Пароль того, кто занял почту раньше, и его письмо больше не работают.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostLoginAsync(email)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.Http.PostAsJsonAsync("/api/auth/confirm-email", new { token = link })).StatusCode);
    }

    [Fact]
    public async Task Second_factor_is_still_required()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = await client.RegisterConfirmedAsync(Gmail());
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Users.Where(u => u.Email == email).ExecuteUpdateAsync(s => s.SetProperty(u => u.TwoFactorEnabled, true));
        }

        var landed = await SignInAsync(api, client, new GoogleIdentity(Guid.NewGuid().ToString("N"), email, OwnsEmail: true));
        Assert.StartsWith("/login#challenge=", landed.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.Null(AuthClient.ReadRefreshCookie(landed));
    }

    [Fact]
    public async Task Forged_cancelled_and_incomplete_attempts_do_not_sign_in()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        api.Google.People["code"] = new GoogleIdentity(Guid.NewGuid().ToString("N"), Gmail(), OwnsEmail: true);

        var started = await StartAsync(client, Registration());
        Assert.Contains("samesite=lax", string.Join(';', started.Headers.GetValues("Set-Cookie")), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("/login?google=failed", (await ReturnAsync(client, started, "code=code", state: "чужое")).Headers.Location!.OriginalString);
        Assert.Equal("/login?google=failed", (await client.Http.GetAsync("/api/auth/google/callback?state=x&code=code")).Headers.Location!.OriginalString);
        Assert.Equal("/login?google=cancelled", (await ReturnAsync(client, started, "error=access_denied")).Headers.Location!.OriginalString);
        Assert.Equal("/login?google=failed", (await ReturnAsync(client, started, "code=unknown")).Headers.Location!.OriginalString);

        // Регистрация без согласий не начинается; без заголовка CSRF — тоже.
        Assert.Equal(HttpStatusCode.BadRequest, (await StartAsync(client, new { accountType = "blogger" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.Http.PostAsJsonAsync("/api/auth/google/start", new { })).StatusCode);
    }

    [Fact]
    public async Task Without_keys_there_is_no_button()
    {
        await using var api = postgres.CreateApi(settings => settings["Google:ClientSecret"] = "");
        var client = new AuthClient(api);
        Assert.False((await client.Http.GetFromJsonAsync<JsonElement>("/api/auth/providers")).GetProperty("google").GetBoolean());
        Assert.Equal("auth.google_disabled", (await AuthClient.ReadProblemAsync(await StartAsync(client, new { }))).Code);
    }
}
