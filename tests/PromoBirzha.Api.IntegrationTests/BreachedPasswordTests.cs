using System.Net;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Пароли из базы утечек и одинаковая блокировка для несуществующих адресов. Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class BreachedPasswordTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly RedisContainer _redis = new RedisBuilder().WithImage("redis:7-alpine").Build();

    public Task InitializeAsync() => _redis.StartAsync();

    public Task DisposeAsync() => _redis.DisposeAsync().AsTask();

    [Fact]
    public async Task Registration_with_a_leaked_password_is_rejected_on_the_password_field()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);

        var response = await client.RegisterAsync(AuthClient.NewEmail(), FakeBreachedPasswords.Leaked);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await AuthClient.ReadProblemAsync(response);
        Assert.NotNull(problem.Errors);
        Assert.Contains("утёкших", Assert.Single(problem.Errors["password"]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Leak_check_that_does_not_answer_does_not_block_registration()
    {
        await using var api = postgres.CreateApi();
        api.Breaches.Unavailable = true;
        var client = new AuthClient(api);

        var response = await client.RegisterAsync(AuthClient.NewEmail(), FakeBreachedPasswords.Leaked);

        Assert.True(response.IsSuccessStatusCode, $"Статус {response.StatusCode}");
    }

    [Fact]
    public async Task Change_password_to_a_leaked_one_is_rejected()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var email = await client.RegisterConfirmedAsync();
        var session = await client.LoginAsync(email);

        var response = await client.SendAsync(HttpMethod.Post, "/api/auth/change-password", session.AccessToken,
            new { currentPassword = AuthClient.Password, newPassword = FakeBreachedPasswords.Leaked });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await AuthClient.ReadProblemAsync(response);
        Assert.NotNull(problem.Errors);
        Assert.True(problem.Errors.ContainsKey("newPassword"));
    }

    [Fact]
    public async Task Unknown_address_is_locked_after_the_same_number_of_failures_as_a_real_account()
    {
        await using var api = postgres.CreateApi(settings => settings["ConnectionStrings:Redis"] = _redis.GetConnectionString());
        var client = new AuthClient(api);
        var email = AuthClient.NewEmail();

        for (var attempt = 1; attempt < 5; attempt++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostLoginAsync(email, "wrong-password-123")).StatusCode);
        }

        var locked = await client.PostLoginAsync(email, "wrong-password-123");
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
        Assert.NotNull(locked.Headers.RetryAfter);
        Assert.Equal("auth.locked_out", (await AuthClient.ReadProblemAsync(locked)).Code);

        // Саму почту в Redis не храним — только хэш.
        using var redis = await ConnectionMultiplexer.ConnectAsync(_redis.GetConnectionString());
        var keys = redis.GetServers()[0].Keys(pattern: "auth:unknown-login:*").Select(k => k.ToString()).ToList();
        Assert.NotEmpty(keys);
        Assert.DoesNotContain(keys, k => k.Contains(email, StringComparison.OrdinalIgnoreCase));
    }
}
