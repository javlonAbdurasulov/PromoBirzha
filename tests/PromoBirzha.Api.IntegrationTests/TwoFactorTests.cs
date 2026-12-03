using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PromoBirzha.Domain.Users;
using PromoBirzha.Infrastructure.Identity;
using PromoBirzha.Infrastructure.Persistence;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>2FA: подключение, вход со вторым фактором, обязательность для админов. Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class TwoFactorTests(PostgresFixture postgres)
{
    private sealed record SetupBody(string Secret, string OtpauthUri);

    private sealed record EnabledBody(List<string> RecoveryCodes);

    [Fact]
    public async Task Admin_reaches_admin_endpoints_only_after_signing_in_with_second_factor()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = await client.RegisterConfirmedAsync();
        await MakeAdminAsync(api, email);

        var withoutSecondFactor = await client.LoginAsync(email);
        Assert.Equal("admin", withoutSecondFactor.User.Role);
        var denied = await client.SendAsync(HttpMethod.Get, "/api/admin/access-check", withoutSecondFactor.AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var recoveryCodes = await EnableTwoFactorAsync(client, withoutSecondFactor.AccessToken);

        var withSecondFactor = await LoginWithSecondFactorAsync(client, email, recoveryCodes[0]);
        var allowed = await client.SendAsync(HttpMethod.Get, "/api/admin/access-check", withSecondFactor.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
    }

    [Fact]
    public async Task Password_alone_is_not_enough_once_two_factor_is_on()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = await client.RegisterConfirmedAsync();
        var session = await client.LoginAsync(email);
        var recoveryCodes = await EnableTwoFactorAsync(client, session.AccessToken);
        Assert.Equal(10, recoveryCodes.Count);

        var login = await client.PostLoginAsync(email);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var body = await login.Content.ReadFromJsonAsync<LoginBody>();
        Assert.NotNull(body);
        Assert.True(body.TwoFactorRequired);
        Assert.Null(body.Session);
        Assert.Null(AuthClient.ReadRefreshCookie(login));

        var wrong = await client.Http.PostAsJsonAsync("/api/auth/login/2fa", new { challengeToken = body.ChallengeToken, code = "000000" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal("auth.invalid_code", (await AuthClient.ReadProblemAsync(wrong)).Code);

        // Код восстановления срабатывает один раз.
        await LoginWithSecondFactorAsync(client, email, recoveryCodes[1]);
        var reused = await client.PostLoginAsync(email);
        var challenge = (await reused.Content.ReadFromJsonAsync<LoginBody>())!.ChallengeToken;
        var again = await client.Http.PostAsJsonAsync("/api/auth/login/2fa", new { challengeToken = challenge, code = recoveryCodes[1] });
        Assert.Equal(HttpStatusCode.Unauthorized, again.StatusCode);
    }

    [Fact]
    public async Task Forged_challenge_token_is_rejected()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);

        var response = await client.Http.PostAsJsonAsync("/api/auth/login/2fa", new { challengeToken = "forged", code = "123456" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("auth.challenge_invalid", (await AuthClient.ReadProblemAsync(response)).Code);
    }

    [Fact]
    public async Task Staff_cannot_switch_two_factor_off()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = await client.RegisterConfirmedAsync();
        await MakeAdminAsync(api, email);
        var session = await client.LoginAsync(email);
        var recoveryCodes = await EnableTwoFactorAsync(client, session.AccessToken);

        var response = await client.SendAsync(
            HttpMethod.Post,
            "/api/auth/2fa/disable",
            session.AccessToken,
            new { password = AuthClient.Password, code = recoveryCodes[0] });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("auth.2fa_required_for_role", (await AuthClient.ReadProblemAsync(response)).Code);
    }

    private static async Task<List<string>> EnableTwoFactorAsync(AuthClient client, string accessToken)
    {
        var setup = await client.SendAsync(HttpMethod.Post, "/api/auth/2fa/setup", accessToken, new { password = AuthClient.Password });
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var secret = await setup.Content.ReadFromJsonAsync<SetupBody>();
        Assert.NotNull(secret);
        Assert.StartsWith("otpauth://totp/", secret.OtpauthUri, StringComparison.Ordinal);

        var code = Totp.Compute(Base32.Decode(secret.Secret), Totp.GetStep(DateTimeOffset.UtcNow));
        var enable = await client.SendAsync(HttpMethod.Post, "/api/auth/2fa/enable", accessToken, new { code });
        Assert.Equal(HttpStatusCode.OK, enable.StatusCode);
        var enabled = await enable.Content.ReadFromJsonAsync<EnabledBody>();
        Assert.NotNull(enabled);
        return enabled.RecoveryCodes;
    }

    private static async Task<LoggedIn> LoginWithSecondFactorAsync(AuthClient client, string email, string code)
    {
        var first = await client.PostLoginAsync(email);
        var body = await first.Content.ReadFromJsonAsync<LoginBody>();
        Assert.NotNull(body);
        Assert.True(body.TwoFactorRequired);

        var second = await client.Http.PostAsJsonAsync("/api/auth/login/2fa", new { challengeToken = body.ChallengeToken, code });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        return await AuthClient.ReadSessionAsync(second);
    }

    private static async Task MakeAdminAsync(ApiFactory api, string email)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        user.ChangeRole(UserRole.Admin);
        await db.SaveChangesAsync();
    }
}
