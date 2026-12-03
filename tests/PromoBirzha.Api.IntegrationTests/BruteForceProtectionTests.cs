using System.Net;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Блокировка после серии неудач и лимит запросов по IP. Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class BruteForceProtectionTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Series_of_wrong_passwords_locks_the_account_with_429()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = await client.RegisterConfirmedAsync();

        for (var attempt = 1; attempt < 5; attempt++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostLoginAsync(email, "wrong-password-123")).StatusCode);
        }

        var locked = await client.PostLoginAsync(email, "wrong-password-123");
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
        Assert.NotNull(locked.Headers.RetryAfter);
        Assert.Equal("auth.locked_out", (await AuthClient.ReadProblemAsync(locked)).Code);

        // Во время блокировки не пускает даже с верным паролем.
        var correct = await client.PostLoginAsync(email);
        Assert.Equal(HttpStatusCode.TooManyRequests, correct.StatusCode);
    }

    [Fact]
    public async Task Too_many_login_requests_get_429_with_retry_after()
    {
        await using var api = postgres.CreateApi(settings =>
        {
            settings["RateLimits:Login:PermitLimit"] = "3";
            settings["RateLimits:Login:WindowSeconds"] = "60";
        });
        var client = new AuthClient(api);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostLoginAsync(AuthClient.NewEmail(), "some-password-123")).StatusCode);
        }

        var limited = await client.PostLoginAsync(AuthClient.NewEmail(), "some-password-123");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);
        Assert.Equal("rate_limited", (await AuthClient.ReadProblemAsync(limited)).Code);
    }
}
