using System.Net;
using System.Net.Http.Json;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Список устройств, отзыв сессий, «выйти со всех», смена пароля. Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class SessionTests(PostgresFixture postgres)
{
    [Fact]
    public async Task User_manages_own_sessions_but_cannot_touch_someone_elses()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var alice = await client.RegisterConfirmedAsync();
        var bob = await client.RegisterConfirmedAsync();
        var aliceLaptop = await client.LoginAsync(alice);
        var alicePhone = await client.LoginAsync(alice);
        var bobLaptop = await client.LoginAsync(bob);

        var aliceSessions = await GetSessionsAsync(client, aliceLaptop.AccessToken);
        Assert.Equal(2, aliceSessions.Count);
        Assert.Single(aliceSessions, s => s.Current);
        var bobSession = Assert.Single(await GetSessionsAsync(client, bobLaptop.AccessToken));

        var foreign = await client.SendAsync(HttpMethod.Delete, $"/api/auth/sessions/{bobSession.Id}", aliceLaptop.AccessToken);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(HttpMethod.Get, "/api/me", bobLaptop.AccessToken)).StatusCode);

        var phone = aliceSessions.Single(s => !s.Current);
        var revoke = await client.SendAsync(HttpMethod.Delete, $"/api/auth/sessions/{phone.Id}", aliceLaptop.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(HttpMethod.Get, "/api/me", alicePhone.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(HttpMethod.Get, "/api/me", aliceLaptop.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task Logout_all_ends_every_session()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = await client.RegisterConfirmedAsync();
        var laptop = await client.LoginAsync(email);
        var phone = await client.LoginAsync(email);

        var response = await client.SendAsync(HttpMethod.Post, "/api/auth/logout-all", laptop.AccessToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(HttpMethod.Get, "/api/me", laptop.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.RefreshAsync(phone.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Changing_password_keeps_this_device_and_signs_out_the_others()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = await client.RegisterConfirmedAsync();
        var laptop = await client.LoginAsync(email);
        var phone = await client.LoginAsync(email);
        const string newPassword = "another-long-password";

        var response = await client.SendAsync(
            HttpMethod.Post,
            "/api/auth/change-password",
            laptop.AccessToken,
            new { currentPassword = AuthClient.Password, newPassword });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(HttpMethod.Get, "/api/me", laptop.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(HttpMethod.Get, "/api/me", phone.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostLoginAsync(email)).StatusCode);
        await client.LoginAsync(email, newPassword);
    }

    [Fact]
    public async Task Changing_password_requires_the_current_one()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var session = await client.LoginAsync(await client.RegisterConfirmedAsync());

        var response = await client.SendAsync(
            HttpMethod.Post,
            "/api/auth/change-password",
            session.AccessToken,
            new { currentPassword = "not-my-password", newPassword = "another-long-password" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await AuthClient.ReadProblemAsync(response);
        Assert.NotNull(problem.Errors);
        Assert.Contains("currentPassword", problem.Errors.Keys);
    }

    [Fact]
    public async Task Protected_endpoints_reject_requests_without_a_token()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);

        var response = await client.Http.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static async Task<List<SessionItem>> GetSessionsAsync(AuthClient client, string accessToken)
    {
        var response = await client.SendAsync(HttpMethod.Get, "/api/auth/sessions", accessToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<List<SessionItem>>() ?? [];
    }
}
