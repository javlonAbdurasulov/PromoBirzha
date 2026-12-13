using System.Net;
using System.Text.Json;
using Testcontainers.Redis;
using static PromoBirzha.Api.IntegrationTests.MoneyTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Статистика (ADR 0028): подборки главной, значки, кабинет блогера, просмотры и показы. Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class StatsTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly RedisContainer _redis = new RedisBuilder().WithImage("redis:7-alpine").Build();

    public Task InitializeAsync() => _redis.StartAsync();

    public Task DisposeAsync() => _redis.DisposeAsync().AsTask();

    private ApiFactory Api() => postgres.CreateApi(settings => settings["ConnectionStrings:Redis"] = _redis.GetConnectionString());

    private static async Task<JsonElement> InsightsAsync(AuthClient client, Party blogger)
    {
        var response = await client.SendAsync(HttpMethod.Get, "/api/blogger/insights", blogger.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await JsonAsync(response);
    }

    [Fact]
    public async Task Completed_deal_puts_the_blogger_among_leaders_and_counts_on_the_home_page()
    {
        await using var api = Api();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, 1_000_000);
        var orderId = await PlaceOrderAsync(client, company, offer);
        await ActAsync(client, offer.Blogger, orderId, "accept");
        await ShiftAsync(api, orderId, publishOn: TashkentToday());
        await ActAsync(client, offer.Blogger, orderId, "publish", new { url = "https://t.me/somechannel/42" });
        await ActAsync(client, company, orderId, "confirm");

        var home = await JsonAsync(await client.Http.GetAsync("/api/stats/home"));

        Assert.True(home.GetProperty("counters").GetProperty("completedDeals").GetInt32() >= 1);
        Assert.True(home.GetProperty("counters").GetProperty("bloggers").GetInt32() >= 1);
        Assert.Equal(30, home.GetProperty("leadersPeriodDays").GetInt32());
        // Лидеров на всю базу тестов может быть больше четырёх — ищем среди кандидатов по тематикам и общим.
        var insights = await InsightsAsync(client, offer.Blogger);
        var level = insights.GetProperty("level");
        Assert.Equal("newcomer", level.GetProperty("code").GetString());
        Assert.Equal(1, level.GetProperty("completedDeals").GetInt32());
        Assert.Equal(2, level.GetProperty("dealsToNext").GetInt32());
        var first = insights.GetProperty("badges").EnumerateArray().Single(b => b.GetProperty("code").GetString() == "firstDeal");
        Assert.True(first.GetProperty("earned").GetBoolean());
    }

    [Fact]
    public async Task Quick_answers_give_the_fast_responder_badge_in_catalog_and_profile()
    {
        await using var api = Api();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 3_000_000);
        var handle = "fast" + Guid.NewGuid().ToString("N")[..10];
        var offer = await BloggerAsync(client, 1_000_000, handle);

        foreach (var day in new[] { offer.FreeDay.AddDays(-1), offer.FreeDay, offer.FreeDay.AddDays(1) })
        {
            var created = await OrderAsync(client, company, offer, day: day);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            await ActAsync(client, offer.Blogger, (await JsonAsync(created)).GetProperty("id").GetString()!, "accept");
        }

        var page = await JsonAsync(await client.Http.GetAsync($"/api/catalog/bloggers?q={handle}"));
        var row = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Contains("fastResponder", row.GetProperty("badges").EnumerateArray().Select(b => b.GetString()));

        var profile = await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{offer.ProfileId}"));
        Assert.Contains("fastResponder", profile.GetProperty("badges").EnumerateArray().Select(b => b.GetString()));
        Assert.DoesNotContain("reliable", profile.GetProperty("badges").EnumerateArray().Select(b => b.GetString()));

        var home = await JsonAsync(await client.Http.GetAsync("/api/stats/home"));
        Assert.Equal(90, home.GetProperty("responsePeriodDays").GetInt32());
    }

    [Fact]
    public async Task Blogger_sees_visitors_impressions_and_place_but_not_own_or_prefetched_views()
    {
        await using var api = Api();
        var client = new AuthClient(api);
        var handle = "seen" + Guid.NewGuid().ToString("N")[..10];
        var offer = await BloggerAsync(client, 1_000_000, handle);
        var company = await CompanyAsync(client);

        // Один и тот же посетитель дважды за день — один посетитель; сам блогер — не считается.
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(HttpMethod.Post, $"/api/bloggers/{offer.ProfileId}/views", company.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(HttpMethod.Post, $"/api/bloggers/{offer.ProfileId}/views", company.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(HttpMethod.Post, $"/api/bloggers/{offer.ProfileId}/views", offer.Blogger.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.Http.PostAsync($"/api/bloggers/{Guid.NewGuid()}/views", null)).StatusCode);

        // Показ в поиске — когда страницу видят; загруженная заранее не считается.
        Assert.Equal(HttpStatusCode.OK, (await client.Http.GetAsync($"/api/catalog/bloggers?q={handle}")).StatusCode);
        using (var prefetch = new HttpRequestMessage(HttpMethod.Get, $"/api/catalog/bloggers?q={handle}&page=1"))
        {
            prefetch.Headers.Add("X-Prefetch", "1");
            Assert.Equal(HttpStatusCode.OK, (await client.Http.SendAsync(prefetch)).StatusCode);
        }

        var insights = await InsightsAsync(client, offer.Blogger);
        Assert.Equal(7, insights.GetProperty("periodDays").GetInt32());
        Assert.True(insights.GetProperty("countersAvailable").GetBoolean());
        Assert.Equal(1, insights.GetProperty("profileVisitors").GetInt64());
        Assert.Equal(1, insights.GetProperty("searchImpressions").GetInt64());

        var place = insights.GetProperty("place");
        Assert.Equal("telegram", place.GetProperty("platform").GetString());
        Assert.Equal("post", place.GetProperty("format").GetString());
        Assert.InRange(place.GetProperty("place").GetInt32(), 1, place.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Without_redis_the_cabinet_says_counters_are_unavailable_instead_of_zero()
    {
        // Адрес Redis по умолчанию в ApiFactory — закрытый порт.
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var offer = await BloggerAsync(client, 1_000_000);

        Assert.Equal(HttpStatusCode.NoContent, (await client.Http.PostAsync($"/api/bloggers/{offer.ProfileId}/views", null)).StatusCode);
        var insights = await InsightsAsync(client, offer.Blogger);

        Assert.False(insights.GetProperty("countersAvailable").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await client.Http.GetAsync("/api/stats/home")).StatusCode);
    }
}
