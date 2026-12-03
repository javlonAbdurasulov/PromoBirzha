using System.Net;
using System.Net.Http.Json;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Регистрация, подтверждение почты, вход, сброс пароля. Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class AuthFlowTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Registered_user_confirms_email_logs_in_and_reads_profile()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = await client.RegisterConfirmedAsync(accountType: "company");

        var session = await client.LoginAsync(email);

        Assert.Equal("company", session.User.Role);
        Assert.True(session.User.EmailConfirmed);
        Assert.False(session.User.TwoFactorEnabled);

        var me = await client.SendAsync(HttpMethod.Get, "/api/me", session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var body = await me.Content.ReadFromJsonAsync<MeBody>();
        Assert.Equal(email, body!.Email);
    }

    [Fact]
    public async Task Login_before_email_confirmation_is_refused()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = AuthClient.NewEmail();
        Assert.Equal(HttpStatusCode.Accepted, (await client.RegisterAsync(email)).StatusCode);

        var response = await client.PostLoginAsync(email);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("auth.email_not_confirmed", (await AuthClient.ReadProblemAsync(response)).Code);
    }

    [Fact]
    public async Task Refresh_token_is_only_in_a_strict_http_only_cookie()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = await client.RegisterConfirmedAsync();

        var response = await client.PostLoginAsync(email);

        var header = AuthClient.RefreshCookieHeader(response);
        Assert.NotNull(header);
        var attributes = header.ToLowerInvariant();
        Assert.Contains("httponly", attributes, StringComparison.Ordinal);
        Assert.Contains("secure", attributes, StringComparison.Ordinal);
        Assert.Contains("samesite=strict", attributes, StringComparison.Ordinal);
        Assert.Contains("path=/api/auth", attributes, StringComparison.Ordinal);

        var refresh = AuthClient.ReadRefreshCookie(response);
        Assert.False(string.IsNullOrEmpty(refresh));
        Assert.DoesNotContain(refresh!, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_email_and_wrong_password_get_the_same_answer()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = await client.RegisterConfirmedAsync();

        var wrongPassword = await client.PostLoginAsync(email, "wrong-password-123");
        var unknownEmail = await client.PostLoginAsync(AuthClient.NewEmail(), "wrong-password-123");

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
        var first = await AuthClient.ReadProblemAsync(wrongPassword);
        var second = await AuthClient.ReadProblemAsync(unknownEmail);
        Assert.Equal("auth.invalid_credentials", first.Code);
        Assert.Equal(first.Code, second.Code);
        Assert.Equal(first.Title, second.Title);
    }

    [Fact]
    public async Task Registering_a_taken_email_looks_the_same_and_warns_the_owner()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = await client.RegisterConfirmedAsync();

        var taken = await client.RegisterAsync(email);
        var fresh = await client.RegisterAsync(AuthClient.NewEmail());

        Assert.Equal(HttpStatusCode.Accepted, taken.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, fresh.StatusCode);
        Assert.Equal(await fresh.Content.ReadAsStringAsync(), await taken.Content.ReadAsStringAsync());
        Assert.Contains(api.Emails.To(email), m => m.Subject.Contains("Попытка регистрации", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Forgot_password_answers_the_same_for_existing_and_unknown_email()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = await client.RegisterConfirmedAsync();
        var unknown = AuthClient.NewEmail();

        var existing = await client.Http.PostAsJsonAsync("/api/auth/forgot-password", new { email });
        var missing = await client.Http.PostAsJsonAsync("/api/auth/forgot-password", new { email = unknown });

        Assert.Equal(HttpStatusCode.Accepted, existing.StatusCode);
        Assert.Equal(existing.StatusCode, missing.StatusCode);
        Assert.Equal(await existing.Content.ReadAsStringAsync(), await missing.Content.ReadAsStringAsync());
        Assert.Contains(api.Emails.To(email), m => m.Body.Contains("/reset-password#token=", StringComparison.Ordinal));
        Assert.Empty(api.Emails.To(unknown));
    }

    [Fact]
    public async Task Password_reset_signs_out_everywhere_and_the_link_works_once()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = await client.RegisterConfirmedAsync();
        var old = await client.LoginAsync(email);

        await client.Http.PostAsJsonAsync("/api/auth/forgot-password", new { email });
        var token = client.LastToken(email, "reset-password");
        const string newPassword = "brand-new-password-1";

        var reset = await client.Http.PostAsJsonAsync("/api/auth/reset-password", new { token, newPassword });
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.RefreshAsync(old.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(HttpMethod.Get, "/api/me", old.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostLoginAsync(email)).StatusCode);
        await client.LoginAsync(email, newPassword);

        var again = await client.Http.PostAsJsonAsync("/api/auth/reset-password", new { token, newPassword = "yet-another-password" });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal("auth.token_invalid", (await AuthClient.ReadProblemAsync(again)).Code);
    }

    [Fact]
    public async Task Fields_missing_from_the_input_dto_are_ignored()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = AuthClient.NewEmail();

        var register = await client.Http.PostAsJsonAsync("/api/auth/register", new
        {
            email,
            password = AuthClient.Password,
            accountType = "blogger",
            acceptedTermsVersion = AuthClient.LegalVersion,
            acceptedPrivacyVersion = AuthClient.LegalVersion,
            role = "admin",
            emailConfirmed = true,
            twoFactorEnabled = true,
            rating = 5,
        });
        Assert.Equal(HttpStatusCode.Accepted, register.StatusCode);

        // emailConfirmed из запроса не сработал: без письма войти нельзя.
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostLoginAsync(email)).StatusCode);

        var confirm = await client.Http.PostAsJsonAsync("/api/auth/confirm-email", new { token = client.LastToken(email, "confirm-email") });
        Assert.Equal(HttpStatusCode.NoContent, confirm.StatusCode);

        var session = await client.LoginAsync(email);
        Assert.Equal("blogger", session.User.Role);
        Assert.False(session.User.TwoFactorEnabled);
    }

    [Fact]
    public async Task Invalid_registration_returns_errors_for_every_field()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);

        var response = await client.Http.PostAsJsonAsync("/api/auth/register", new
        {
            email = "not-an-email",
            password = "short",
            accountType = "blogger",
            acceptedTermsVersion = "1999-01-01",
            acceptedPrivacyVersion = AuthClient.LegalVersion,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await AuthClient.ReadProblemAsync(response);
        Assert.Equal("validation.failed", problem.Code);
        Assert.NotNull(problem.Errors);
        Assert.Contains("email", problem.Errors.Keys);
        Assert.Contains("password", problem.Errors.Keys);
        Assert.Contains("acceptedTermsVersion", problem.Errors.Keys);
        Assert.DoesNotContain("acceptedPrivacyVersion", problem.Errors.Keys);
        Assert.Matches("^[0-9a-f]{32}$", problem.TraceId);
    }
}
