using System.Net;
using static PromoBirzha.Api.IntegrationTests.MoneyTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Аудитория аккаунта и пример к цене (ADR 0030). Галерея и видео — в тестах файлов (нужно хранилище). Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class ProfileExtrasTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Declared_audience_is_shown_to_customers_with_its_level()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var offer = await BloggerAsync(client, 1_000_000);

        var bad = await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{offer.ChannelId}/audience", offer.Blogger.Token, new
        {
            audience = new { femalePercent = 64, ages = new[] { 10, 10 }, cities = Array.Empty<object>() },
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var saved = await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{offer.ChannelId}/audience", offer.Blogger.Token, new
        {
            audience = new { femalePercent = 64, ages = new[] { 3, 31, 40, 18, 8 }, cities = new[] { new { name = "Ташкент", percent = 62 } } },
        });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal("declared", (await JsonAsync(saved)).GetProperty("audience").GetProperty("level").GetString());

        var profile = await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{offer.ProfileId}"));
        var audience = profile.GetProperty("channels")[0].GetProperty("audience").GetProperty("audience");
        Assert.Equal(64, audience.GetProperty("femalePercent").GetInt32());
        Assert.Equal("Ташкент", audience.GetProperty("cities")[0].GetProperty("name").GetString());

        var removed = await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{offer.ChannelId}/audience", offer.Blogger.Token, new { audience = (object?)null });
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await JsonAsync(removed)).GetProperty("audience").ValueKind);
    }

    [Fact]
    public async Task Price_example_must_be_a_post_on_the_same_platform()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var offer = await BloggerAsync(client, 1_000_000);

        var foreign = await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{offer.ChannelId}/prices", offer.Blogger.Token, new
        {
            prices = new[] { new { format = "post", price = Amount(1_000_000), exampleUrl = "https://www.instagram.com/p/abc/" } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);

        var saved = await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{offer.ChannelId}/prices", offer.Blogger.Token, new
        {
            prices = new[] { new { format = "post", price = Amount(1_000_000), exampleUrl = "https://t.me/somechannel/15" } },
        });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var profile = await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{offer.ProfileId}"));
        Assert.Equal("https://t.me/somechannel/15", profile.GetProperty("channels")[0].GetProperty("prices")[0].GetProperty("exampleUrl").GetString());
    }
}
