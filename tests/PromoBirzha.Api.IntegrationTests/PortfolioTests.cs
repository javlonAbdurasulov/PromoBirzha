using System.Net;
using System.Text.Json;
using static PromoBirzha.Api.IntegrationTests.CatalogTestKit;
using static PromoBirzha.Api.IntegrationTests.MoneyTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Профиль блогера подробнее (ADR 0029): «О себе» блоками, языки, портфолио, работы из сделок. Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class PortfolioTests(PostgresFixture postgres)
{
    private static Task<HttpResponseMessage> AddAsync(AuthClient client, string token, string url, string caption = "Обзор новой кофейни", long? views = 45_000) =>
        client.SendAsync(HttpMethod.Post, "/api/blogger/portfolio", token, new { url, caption, views });

    private static async Task<JsonElement> PublicAsync(AuthClient client, string profileId) =>
        await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{profileId}"));

    [Fact]
    public async Task Story_blocks_and_languages_are_saved_and_shown_to_customers()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var token = await BloggerWithProfileAsync(client);

        var saved = await client.SendAsync(HttpMethod.Put, "/api/blogger/profile", token, new
        {
            displayName = "Дилноза Каримова",
            niche = "Еда и рестораны",
            city = "Ташкент",
            about = "Пишу про еду Ташкента",
            languages = new[] { "uzbek", "russian" },
            story = new { audience = "Женщины 20–35, Ташкент", brands = "Evos, Safia", notAdvertising = "Ставки и алкоголь", workStyle = (string?)null },
        });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var own = await JsonAsync(saved);
        Assert.Equal(new[] { "uzbek", "russian" }, own.GetProperty("languages").EnumerateArray().Select(l => l.GetString()!).ToList());

        var profile = await PublicAsync(client, own.GetProperty("id").GetString()!);
        Assert.Equal("Evos, Safia", profile.GetProperty("story").GetProperty("brands").GetString());
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("story").GetProperty("workStyle").ValueKind);

        // Старый клиент без новых полей ничего не стирает.
        var old = await client.SendAsync(HttpMethod.Put, "/api/blogger/profile", token, new { displayName = "Дилноза Каримова", niche = "Еда и рестораны", city = "Ташкент", about = "Пишу про еду" });
        Assert.Equal("Ставки и алкоголь", (await JsonAsync(old)).GetProperty("story").GetProperty("notAdvertising").GetString());

        var bad = await client.SendAsync(HttpMethod.Put, "/api/blogger/profile", token, new { displayName = "Дилноза", niche = "Еда", languages = new[] { "uzbek", "uzbek" } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Catalog_filters_by_content_language()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var marker = NewMarker();
        var uzbek = await BloggerAsync(client, $"Узбекский {marker}", $"{marker}_uz", 10_000, 3_000, "50000000");
        await BloggerAsync(client, $"Без языка {marker}", $"{marker}_none", 10_000, 3_000, "50000000");
        var set = await client.SendAsync(HttpMethod.Put, "/api/blogger/profile", uzbek.Token, new
        {
            displayName = $"Узбекский {marker}",
            niche = "Еда и рестораны",
            languages = new[] { "uzbek" },
        });
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);

        Assert.Equal(new[] { $"Узбекский {marker}" }, Names(await SearchAsync(client, $"q={marker}&language=uzbek")));
        Assert.Equal(2, Names(await SearchAsync(client, $"q={marker}")).Count);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.Http.GetAsync("/api/catalog/bloggers?language=klingon")).StatusCode);
    }

    [Fact]
    public async Task Blogger_adds_up_to_nine_works_with_links_to_the_four_platforms()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var token = await BloggerWithProfileAsync(client);

        var added = await AddAsync(client, token, "https://www.instagram.com/reel/C1abcDEF/");
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        var item = await JsonAsync(added);
        Assert.Equal("instagram", item.GetProperty("platform").GetString());
        Assert.False(item.GetProperty("fromDeal").GetBoolean());

        Assert.Equal(HttpStatusCode.BadRequest, (await AddAsync(client, token, "https://example.com/my-post")).StatusCode);

        for (var i = 0; i < 8; i++)
        {
            Assert.Equal(HttpStatusCode.Created, (await AddAsync(client, token, $"https://t.me/tashkent_food/{i + 10}")).StatusCode);
        }

        var full = await AddAsync(client, token, "https://t.me/tashkent_food/99");
        Assert.Equal(HttpStatusCode.BadRequest, full.StatusCode);
        Assert.Equal("portfolio.full", (await JsonAsync(full)).GetProperty("code").GetString());

        var id = item.GetProperty("id").GetString();
        var updated = await client.SendAsync(HttpMethod.Put, $"/api/blogger/portfolio/{id}", token, new { caption = "Рилс для Kofe Lab", views = 120_000 });
        Assert.Equal("Рилс для Kofe Lab", (await JsonAsync(updated)).GetProperty("caption").GetString());
        // Комментарий необязателен (ADR 0046): стёрли — работа осталась.
        var cleared = await client.SendAsync(HttpMethod.Put, $"/api/blogger/portfolio/{id}", token, new { });
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.Equal(string.Empty, (await JsonAsync(cleared)).GetProperty("caption").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(HttpMethod.Delete, $"/api/blogger/portfolio/{id}", token)).StatusCode);

        var own = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/blogger/portfolio", token));
        Assert.Equal(8, own.GetArrayLength());

        // Чужую работу не видно и не удалить.
        var stranger = await BloggerWithProfileAsync(client, "Другой блогер");
        var foreign = own[0].GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Delete, $"/api/blogger/portfolio/{foreign}", stranger)).StatusCode);
    }

    [Fact]
    public async Task Completed_deal_becomes_a_confirmed_work_once_and_comes_first()
    {
        await using var api = Api();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await MoneyTestKit.BloggerAsync(client, 1_000_000);
        var orderId = await PlaceOrderAsync(client, company, offer);

        // Пока сделка не завершена — нельзя.
        var early = await client.SendAsync(HttpMethod.Post, "/api/blogger/portfolio/deals", offer.Blogger.Token, new { orderId });
        Assert.Equal(HttpStatusCode.BadRequest, early.StatusCode);

        await ActAsync(client, offer.Blogger, orderId, "accept");
        await ShiftAsync(api, orderId, publishOn: TashkentToday());
        await ActAsync(client, offer.Blogger, orderId, "publish", new { url = "https://t.me/somechannel/42" });
        await ActAsync(client, company, orderId, "confirm");

        Assert.Equal(HttpStatusCode.Created, (await AddAsync(client, offer.Blogger.Token, "https://t.me/somechannel/7")).StatusCode);
        var deal = await client.SendAsync(HttpMethod.Post, "/api/blogger/portfolio/deals", offer.Blogger.Token, new { orderId, caption = "Пост для кофейни" });
        Assert.Equal(HttpStatusCode.Created, deal.StatusCode);
        var item = await JsonAsync(deal);
        Assert.True(item.GetProperty("fromDeal").GetBoolean());
        Assert.Equal("https://t.me/somechannel/42", item.GetProperty("url").GetString());
        Assert.Equal(Day(TashkentToday()), item.GetProperty("dealOn").GetString());

        var again = await client.SendAsync(HttpMethod.Post, "/api/blogger/portfolio/deals", offer.Blogger.Token, new { orderId });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        // Компания не может добавить чужую сделку себе в работы (у неё нет профиля блогера).
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(HttpMethod.Post, "/api/blogger/portfolio/deals", company.Token, new { orderId })).StatusCode);

        var portfolio = (await PublicAsync(client, offer.ProfileId)).GetProperty("portfolio");
        Assert.Equal(2, portfolio.GetArrayLength());
        Assert.True(portfolio[0].GetProperty("fromDeal").GetBoolean());
    }

    private ApiFactory Api() => postgres.CreateApi();
}
