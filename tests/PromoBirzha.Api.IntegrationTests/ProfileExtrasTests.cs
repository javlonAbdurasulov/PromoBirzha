using System.Net;
using static PromoBirzha.Api.IntegrationTests.MoneyTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Аудитория аккаунта (ADR 0030, 0033) и пример к цене (ADR 0030). Галерея и видео — в тестах файлов (нужно хранилище). Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class ProfileExtrasTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Telegram_audience_is_subscriber_languages_shown_to_customers_with_its_level()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var offer = await BloggerAsync(client, 1_000_000);
        var url = $"/api/blogger/channels/{offer.ChannelId}/audience";

        // Telegram не показывает пол и возраст — у канала только языки подписчиков.
        var gender = await client.SendAsync(HttpMethod.Put, url, offer.Blogger.Token, new
        {
            audience = new { femalePercent = 64, ages = Array.Empty<int>(), cities = Array.Empty<object>() },
        });
        Assert.Equal(HttpStatusCode.BadRequest, gender.StatusCode);
        Assert.Equal("audience.telegram_languages_only", (await AuthClient.ReadProblemAsync(gender)).Code);

        var saved = await client.SendAsync(HttpMethod.Put, url, offer.Blogger.Token, new
        {
            audience = new
            {
                femalePercent = (int?)null,
                languages = new[] { new { language = "uzbek", percent = 58 }, new { language = "russian", percent = 42 } },
            },
        });
        Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
        Assert.Equal("declared", (await JsonAsync(saved)).GetProperty("audience").GetProperty("level").GetString());

        var profile = await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{offer.ProfileId}"));
        var audience = profile.GetProperty("channels")[0].GetProperty("audience").GetProperty("audience");
        Assert.Equal(System.Text.Json.JsonValueKind.Null, audience.GetProperty("femalePercent").ValueKind);
        Assert.Equal("uzbek", audience.GetProperty("languages")[0].GetProperty("language").GetString());
        Assert.Equal(58, audience.GetProperty("languages")[0].GetProperty("percent").GetInt32());

        var removed = await client.SendAsync(HttpMethod.Put, url, offer.Blogger.Token, new { audience = (object?)null });
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await JsonAsync(removed)).GetProperty("audience").ValueKind);
    }

    [Fact]
    public async Task Instagram_audience_uses_its_seven_age_groups_and_both_genders()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var offer = await BloggerAsync(client, 1_000_000);
        var instagram = await AddChannelAsync(client, offer.Blogger.Token, "instagram", "tashkent.food" + Guid.NewGuid().ToString("N")[..6]);
        var url = $"/api/blogger/channels/{instagram.GetProperty("id").GetString()}/audience";

        var oldGroups = await client.SendAsync(HttpMethod.Put, url, offer.Blogger.Token, new
        {
            audience = new { femalePercent = 64, ages = new[] { 3, 31, 40, 18, 8 }, cities = Array.Empty<object>() },
        });
        Assert.Equal(HttpStatusCode.BadRequest, oldGroups.StatusCode);
        Assert.Equal("audience.invalid", (await AuthClient.ReadProblemAsync(oldGroups)).Code);

        var saved = await client.SendAsync(HttpMethod.Put, url, offer.Blogger.Token, new
        {
            audience = new
            {
                femalePercent = 28,
                ages = new[] { 2, 30, 41, 16, 6, 3, 2 },
                cities = new[] { new { name = "Ташкент", percent = 62 } },
            },
        });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var audience = (await JsonAsync(saved)).GetProperty("audience").GetProperty("audience");
        Assert.Equal(28, audience.GetProperty("femalePercent").GetInt32());
        Assert.Equal(7, audience.GetProperty("ageGroups").GetArrayLength());
        Assert.Equal("65+", audience.GetProperty("ageGroups")[6].GetString());
        Assert.Equal("Ташкент", audience.GetProperty("cities")[0].GetProperty("name").GetString());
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
