using System.Net;
using static PromoBirzha.Api.IntegrationTests.CatalogTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Каталог блогеров: строки, фильтры, сортировка, страницы, проверка ввода. Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class CatalogTests(PostgresFixture postgres)
{
    [Fact]
    public async Task One_row_per_blogger_with_price_of_the_selected_format_and_next_free_date()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var marker = NewMarker();

        var dilnoza = await BloggerAsync(client, $"Дилноза {marker}", $"{marker}_main", 48_000, 12_000, "120000000", freeDay: SafeFutureDay);

        // Второй канал того же блогера с меньшим охватом — строка всё равно одна, с большим охватом.
        var second = await ChannelAsync(client, dilnoza.Token, "telegram", $"{marker}_second", 5_000, 900);
        await PriceAsync(client, dilnoza.Token, second, "post", "30000000");

        // Без цены на пост — в каталоге не виден: заказать нечего.
        await BloggerAsync(client, $"Без цены {marker}", $"{marker}_noprice", 90_000, 30_000, priceAmount: null);

        var page = await SearchAsync(client, $"q={marker}");

        Assert.Equal(1, page.GetProperty("total").GetInt32());
        Assert.Equal("telegram", page.GetProperty("platform").GetString());
        Assert.Equal("post", page.GetProperty("format").GetString());
        Assert.Equal("recommended", page.GetProperty("sort").GetString());

        var row = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(dilnoza.ProfileId, row.GetProperty("profileId").GetString());
        var channel = row.GetProperty("channel");
        Assert.Equal($"{marker}_main", channel.GetProperty("handle").GetString());
        Assert.Equal($"https://t.me/{marker}_main", channel.GetProperty("url").GetString());
        Assert.Equal(12_000, channel.GetProperty("averageViews").GetInt64());
        Assert.Equal(30, channel.GetProperty("statsPeriodDays").GetInt32());
        Assert.Equal("declared", channel.GetProperty("statsLevel").GetString());
        Assert.False(channel.GetProperty("ownershipVerified").GetBoolean());

        var price = row.GetProperty("price");
        Assert.Equal("post", price.GetProperty("format").GetString());
        Assert.Equal("120000000", price.GetProperty("price").GetProperty("amount").GetString());
        Assert.Equal("UZS", price.GetProperty("price").GetProperty("currency").GetString());
        Assert.Equal(Day(SafeFutureDay), row.GetProperty("nextFreeDate").GetString());

        // Код подтверждения владения в каталог не попадает.
        Assert.DoesNotContain("PB-", page.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Filters_narrow_the_list()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var marker = NewMarker();
        var farDay = SafeFutureDay.AddDays(20);

        await BloggerAsync(client, $"Дешёвый {marker}", $"{marker}_cheap", 3_000, 800, "20000000", city: "Самарканд", freeDay: SafeFutureDay);
        await BloggerAsync(client, $"Средний {marker}", $"{marker}_mid", 40_000, 9_000, "90000000", freeDay: farDay);
        await BloggerAsync(client, $"Крупный {marker}", $"{marker}_big", 300_000, 70_000, "600000000");
        await BloggerAsync(client, $"Тайный {marker}", $"{marker}_quiet", 10_000, averageViews: null, "50000000");

        Assert.Equal(4, (await SearchAsync(client, $"q={marker}")).GetProperty("total").GetInt32());

        Assert.Equal(
            new[] { $"Средний {marker}", $"Крупный {marker}" },
            Names(await SearchAsync(client, $"q={marker}&minViews=5000&sort=priceAsc")));
        Assert.Equal(
            new[] { $"Дешёвый {marker}", $"Тайный {marker}", $"Средний {marker}" },
            Names(await SearchAsync(client, $"q={marker}&maxPrice=90000000&sort=priceAsc")));
        Assert.Equal(new[] { $"Крупный {marker}" }, Names(await SearchAsync(client, $"q={marker}&minSubscribers=100000")));
        Assert.Equal(new[] { $"Дешёвый {marker}" }, Names(await SearchAsync(client, $"q={marker}&city=самарканд")));
        Assert.Equal(new[] { $"Средний {marker}" }, Names(await SearchAsync(client, $"q={marker}&freeFrom={Day(farDay)}&freeTo={Day(farDay.AddDays(3))}")));
        Assert.Equal(new[] { $"Дешёвый {marker}" }, Names(await SearchAsync(client, $"q={marker}&freeFrom={Day(SafeFutureDay)}")));

        // Поиск по части имени аккаунта и без учёта регистра.
        Assert.Equal(new[] { $"Крупный {marker}" }, Names(await SearchAsync(client, $"q={marker.ToUpperInvariant()}_BIG")));

        // Сортировки.
        Assert.Equal(
            new[] { $"Крупный {marker}", $"Средний {marker}", $"Дешёвый {marker}", $"Тайный {marker}" },
            Names(await SearchAsync(client, $"q={marker}&sort=viewsDesc")));
        Assert.Equal(
            new[] { $"Крупный {marker}", $"Средний {marker}", $"Тайный {marker}", $"Дешёвый {marker}" },
            Names(await SearchAsync(client, $"q={marker}&sort=subscribersDesc")));
    }

    [Fact]
    public async Task Topic_filter_finds_bloggers_who_chose_it()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var marker = NewMarker();

        await BloggerAsync(client, $"Еда {marker}", $"{marker}_food", 20_000, 5_000, "50000000", topics: ["food"]);
        await BloggerAsync(client, $"Гаджеты {marker}", $"{marker}_tech", 30_000, 6_000, "60000000", topics: ["tech", "food"]);
        await BloggerAsync(client, $"Без тематик {marker}", $"{marker}_none", 40_000, 7_000, "70000000");

        Assert.Equal(
            new[] { $"Гаджеты {marker}", $"Еда {marker}" },
            Names(await SearchAsync(client, $"q={marker}&topic=food&sort=subscribersDesc")));
        Assert.Equal(new[] { $"Гаджеты {marker}" }, Names(await SearchAsync(client, $"q={marker}&topic=TECH")));
        Assert.Empty(Names(await SearchAsync(client, $"q={marker}&topic=gaming")));

        var row = (await SearchAsync(client, $"q={marker}&topic=tech")).GetProperty("items")[0];
        Assert.Equal(new[] { "tech", "food" }, row.GetProperty("topics").EnumerateArray().Select(t => t.GetString()).ToArray());

        var without = (await SearchAsync(client, $"q={marker}_none")).GetProperty("items")[0];
        Assert.Empty(without.GetProperty("topics").EnumerateArray());

        var invalid = await client.Http.GetAsync("/api/catalog/bloggers?topic=cooking");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task Recommended_order_puts_confirmed_accounts_first_and_verified_only_filter_keeps_them()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var marker = NewMarker();
        var admin = await AdminWithSecondFactorAsync(api, client);

        await BloggerAsync(client, $"Большой {marker}", $"{marker}_large", 200_000, 50_000, "500000000");
        var small = await BloggerAsync(client, $"Подтверждённый {marker}", $"{marker}_owner", 8_000, 2_000, "40000000");
        await ApproveOwnershipAsync(client, small, admin);

        Assert.Equal(new[] { $"Подтверждённый {marker}", $"Большой {marker}" }, Names(await SearchAsync(client, $"q={marker}")));

        var verified = await SearchAsync(client, $"q={marker}&verifiedOnly=true");
        var row = Assert.Single(verified.GetProperty("items").EnumerateArray());
        Assert.True(row.GetProperty("channel").GetProperty("ownershipVerified").GetBoolean());
    }

    [Fact]
    public async Task Pages_and_formats_of_other_platforms()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var marker = NewMarker();

        for (var i = 1; i <= 3; i++)
        {
            await BloggerAsync(client, $"Блогер {i} {marker}", $"{marker}_{i}", 1_000 * i, 500 * i, $"{i}0000000");
        }

        var storyteller = await BloggerAsync(
            client, $"Сторис {marker}", $"{marker}.stories", 20_000, 6_000, "35000000", platform: "instagram", format: "story");

        var second = await SearchAsync(client, $"q={marker}&sort=priceAsc&pageSize=2&page=2");
        Assert.Equal(3, second.GetProperty("total").GetInt32());
        Assert.Equal(2, second.GetProperty("page").GetInt32());
        Assert.Equal(new[] { $"Блогер 3 {marker}" }, Names(second));

        // Пустая страница за концом списка — не ошибка.
        Assert.Empty(Names(await SearchAsync(client, $"q={marker}&pageSize=2&page=5")));

        // Instagram: по умолчанию первый формат площадки (post) — у блогера только сторис, его там нет.
        var instagramPosts = await SearchAsync(client, $"q={marker}&platform=instagram");
        Assert.Equal("post", instagramPosts.GetProperty("format").GetString());
        Assert.Empty(Names(instagramPosts));

        var stories = await SearchAsync(client, $"q={marker}&platform=instagram&format=story");
        var row = Assert.Single(stories.GetProperty("items").EnumerateArray());
        Assert.Equal(storyteller.ProfileId, row.GetProperty("profileId").GetString());
        Assert.Equal("instagram", row.GetProperty("channel").GetProperty("platform").GetString());
    }

    [Fact]
    public async Task Invalid_filters_get_400_with_field_errors()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var past = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-10);

        var response = await client.Http.GetAsync(
            $"/api/catalog/bloggers?platform=1&minViews=abc&maxPrice=-5&pageSize=500&sort=cheap&freeFrom={Day(past)}&freeTo={Day(past.AddDays(1))}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await AuthClient.ReadProblemAsync(response);
        Assert.Equal("validation.failed", problem.Code);
        Assert.NotNull(problem.Errors);
        foreach (var field in new[] { "platform", "minViews", "maxPrice", "pageSize", "sort", "freeTo" })
        {
            Assert.True(problem.Errors.ContainsKey(field), $"Нет ошибки поля {field}");
        }

        var wrongFormat = await client.Http.GetAsync("/api/catalog/bloggers?platform=telegram&format=story");
        Assert.Equal(HttpStatusCode.BadRequest, wrongFormat.StatusCode);
        Assert.True((await AuthClient.ReadProblemAsync(wrongFormat)).Errors!.ContainsKey("format"));
    }

    [Fact]
    public async Task Facets_count_bloggers_by_city_ignoring_case()
    {
        await using var api = postgres.CreateApi(settings => settings["Catalog:FacetLimit"] = "100");
        var client = new AuthClient(api);
        var marker = NewMarker();
        var city = $"Город{marker}";

        await BloggerAsync(client, $"Первый {marker}", $"{marker}_one", 1_000, 300, "10000000", city: city);
        await BloggerAsync(client, $"Второй {marker}", $"{marker}_two", 1_000, 300, "10000000", city: city.ToLowerInvariant());
        await BloggerAsync(client, $"Без цены {marker}", $"{marker}_three", 1_000, 300, priceAmount: null, city: city);

        var response = await client.Http.GetAsync("/api/catalog/facets?platform=telegram");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var facets = await JsonAsync(response);

        var entry = facets.GetProperty("cities").EnumerateArray()
            .Single(c => string.Equals(c.GetProperty("value").GetString(), city, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, entry.GetProperty("count").GetInt32());
    }
}
