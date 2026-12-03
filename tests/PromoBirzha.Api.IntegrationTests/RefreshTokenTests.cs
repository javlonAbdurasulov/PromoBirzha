using System.Net;
using System.Net.Http.Json;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Ротация refresh-токена, окно на гонку вкладок, CSRF-заголовок, выход. Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class RefreshTokenTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Reusing_an_old_refresh_token_revokes_the_whole_session()
    {
        await using var api = postgres.CreateApi(settings => settings["Auth:RefreshReuseGracePeriod"] = "00:00:00");
        var client = new AuthClient(api);
        var first = await client.LoginAsync(await client.RegisterConfirmedAsync());

        var rotated = await client.RefreshAsync(first.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var second = AuthClient.ReadRefreshCookie(rotated);
        Assert.False(string.IsNullOrEmpty(second));
        Assert.NotEqual(first.RefreshToken, second);

        var reuse = await client.RefreshAsync(first.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);
        Assert.Equal("auth.refresh_reused", (await AuthClient.ReadProblemAsync(reuse)).Code);

        // Отозвано всё семейство: и новый токен, и access-токен этой сессии.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.RefreshAsync(second!)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(HttpMethod.Get, "/api/me", first.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task Old_token_inside_the_race_window_gets_an_access_token_but_no_new_cookie()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var first = await client.LoginAsync(await client.RegisterConfirmedAsync());

        var firstTab = await client.RefreshAsync(first.RefreshToken);
        var secondTab = await client.RefreshAsync(first.RefreshToken);

        Assert.Equal(HttpStatusCode.OK, firstTab.StatusCode);
        Assert.Equal(HttpStatusCode.OK, secondTab.StatusCode);
        Assert.Null(AuthClient.ReadRefreshCookie(secondTab));
        var body = await secondTab.Content.ReadFromJsonAsync<SessionBody>();
        Assert.False(string.IsNullOrEmpty(body?.AccessToken));

        var next = AuthClient.ReadRefreshCookie(firstTab);
        Assert.Equal(HttpStatusCode.OK, (await client.RefreshAsync(next!)).StatusCode);
    }

    [Fact]
    public async Task Refresh_without_the_csrf_header_is_rejected()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var session = await client.LoginAsync(await client.RegisterConfirmedAsync());

        var response = await client.RefreshAsync(session.RefreshToken, withCsrfHeader: false);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("csrf.header_missing", (await AuthClient.ReadProblemAsync(response)).Code);
    }

    [Fact]
    public async Task Logout_clears_the_cookie_and_ends_the_session()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var session = await client.LoginAsync(await client.RegisterConfirmedAsync());

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        request.Headers.Add("Cookie", $"{AuthClient.CookieName}={session.RefreshToken}");
        request.Headers.Add(AuthClient.CsrfHeader, "1");
        var logout = await client.Http.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(string.Empty, AuthClient.ReadRefreshCookie(logout));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.RefreshAsync(session.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(HttpMethod.Get, "/api/me", session.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task Tokens_and_passwords_never_reach_the_logs()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = await client.RegisterConfirmedAsync();
        var session = await client.LoginAsync(email);
        var refreshed = await client.RefreshAsync(session.RefreshToken);
        await client.Http.PostAsJsonAsync("/api/auth/forgot-password", new { email });
        var resetToken = client.LastToken(email, "reset-password");

        var secrets = new[] { AuthClient.Password, session.AccessToken, session.RefreshToken, AuthClient.ReadRefreshCookie(refreshed)!, resetToken };
        var lines = api.Logs.Events
            .Select(e => e.RenderMessage() + " " + string.Join(" ", e.Properties.Values.Select(v => v.ToString())))
            .ToList();

        Assert.NotEmpty(lines);
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(lines, line => line.Contains(secret, StringComparison.Ordinal));
        }
    }
}
