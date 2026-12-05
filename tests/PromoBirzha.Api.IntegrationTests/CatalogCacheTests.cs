using StackExchange.Redis;
using Testcontainers.Redis;
using static PromoBirzha.Api.IntegrationTests.CatalogTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Кэш каталога в Redis: страница берётся из кэша и сбрасывается сразу, как только блогер меняет данные. Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class CatalogCacheTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly RedisContainer _redis = new RedisBuilder().WithImage("redis:7-alpine").Build();

    public Task InitializeAsync() => _redis.StartAsync();

    public Task DisposeAsync() => _redis.DisposeAsync().AsTask();

    [Fact]
    public async Task Cached_page_is_dropped_as_soon_as_a_price_changes()
    {
        await using var api = postgres.CreateApi(settings => settings["ConnectionStrings:Redis"] = _redis.GetConnectionString());
        var client = new AuthClient(api);
        var marker = NewMarker();
        var blogger = await BloggerAsync(client, $"Кэш {marker}", $"{marker}_cache", 10_000, 3_000, "50000000");

        using var redis = await ConnectionMultiplexer.ConnectAsync(_redis.GetConnectionString());
        var server = redis.GetServers()[0];
        var database = redis.GetDatabase();

        var first = await SearchAsync(client, $"q={marker}");
        Assert.Equal("50000000", Amount(first));
        Assert.NotEmpty(server.Keys(pattern: "catalog:*:search:*").ToList());

        // Повтор того же запроса — из кэша, с тем же ответом.
        Assert.Equal(first.GetRawText(), (await SearchAsync(client, $"q={marker}")).GetRawText());

        var generation = (long?)await database.StringGetAsync("catalog:generation") ?? 0;
        await PriceAsync(client, blogger.Token, blogger.ChannelId, "post", "70000000");
        Assert.True((long?)await database.StringGetAsync("catalog:generation") > generation);

        Assert.Equal("70000000", Amount(await SearchAsync(client, $"q={marker}")));
    }

    [Fact]
    public async Task Catalog_works_when_redis_is_down()
    {
        // Адрес по умолчанию в ApiFactory — закрытый порт: Redis «упал».
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var marker = NewMarker();
        await BloggerAsync(client, $"Без Redis {marker}", $"{marker}_noredis", 10_000, 3_000, "50000000");

        Assert.Equal("50000000", Amount(await SearchAsync(client, $"q={marker}")));
        Assert.Equal("50000000", Amount(await SearchAsync(client, $"q={marker}")));
    }

    private static string? Amount(System.Text.Json.JsonElement page) =>
        page.GetProperty("items")[0].GetProperty("price").GetProperty("price").GetProperty("amount").GetString();
}
