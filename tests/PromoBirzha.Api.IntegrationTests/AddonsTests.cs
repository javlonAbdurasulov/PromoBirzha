using System.Net;
using System.Text.Json;
using static PromoBirzha.Api.IntegrationTests.MoneyTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Допы внутри заказа (ADR 0044) и персональные цены (ADR 0045). Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class AddonsTests(PostgresFixture postgres)
{
    private const string Post = "https://t.me/somechannel/12";

    private static Task<HttpResponseMessage> OfferAsync(AuthClient client, Party who, string orderId, long sums, string text = "Сторис на следующий день", Guid? requestId = null) =>
        client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/addons", who.Token, new { requestId = requestId ?? Guid.NewGuid(), text, price = Amount(sums) });

    private static async Task<string> OfferedAsync(AuthClient client, Party who, string orderId, long sums)
    {
        var response = await OfferAsync(client, who, orderId, sums);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("addons").EnumerateArray().Last().GetProperty("id").GetString()!;
    }

    private static Task<HttpResponseMessage> AnswerAsync(AuthClient client, Party who, string orderId, string addonId, string action) =>
        client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/addons/{addonId}/{action}", who.Token);

    private static async Task<string> CodeAsync(HttpResponseMessage response) => (await AuthClient.ReadProblemAsync(response)).Code;

    private static string PriceOf(JsonElement order) => order.GetProperty("price").GetProperty("amount").GetString()!;

    private static string StateOf(JsonElement order, string addonId) =>
        order.GetProperty("addons").EnumerateArray().Single(a => a.GetProperty("id").GetString() == addonId).GetProperty("state").GetString()!;

    private static async Task<JsonElement> OrderAsync(AuthClient client, Party who, string orderId) =>
        await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/orders/{orderId}", who.Token));

    private static async Task<string> AcceptedAsync(AuthClient client, Party company, BloggerOffer offer)
    {
        var id = await PlaceOrderAsync(client, company, offer);
        await ActAsync(client, offer.Blogger, id, "accept");
        return id;
    }

    private static async Task PublishAsync(ApiFactory api, AuthClient client, BloggerOffer offer, string orderId)
    {
        await ShiftAsync(api, orderId, publishOn: TashkentToday());
        await ActAsync(client, offer.Blogger, orderId, "publish", new { url = Post });
    }

    [Fact]
    public async Task Accepted_addon_is_frozen_with_the_order_and_paid_out_with_it()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, 500_000);
        var orderId = await AcceptedAsync(client, company, offer);

        var addon = await OfferedAsync(client, offer.Blogger, orderId, 200_000);
        // Предложение денег не двигает; согласиться за другую сторону нельзя.
        Assert.Equal(Sums(500_000), Available(await WalletAsync(client, company)));
        Assert.Equal("addon.own_offer", await CodeAsync(await AnswerAsync(client, offer.Blogger, orderId, addon, "accept")));

        var order = await JsonAsync(await AnswerAsync(client, company, orderId, addon, "accept"));
        Assert.Equal((Sums(700_000), "accepted"), (PriceOf(order), StateOf(order, addon)));
        // Повтор после обрыва связи — тот же ответ, второй раз деньги не списываются.
        Assert.Equal(Sums(700_000), PriceOf(await JsonAsync(await AnswerAsync(client, company, orderId, addon, "accept"))));
        var wallet = await WalletAsync(client, company);
        Assert.Equal((Sums(300_000), Sums(700_000)), (Available(wallet), InOrders(wallet)));

        await PublishAsync(api, client, offer, orderId);
        await ActAsync(client, company, orderId, "confirm");
        Assert.Equal(Sums(700_000 - 12_000), Available(await WalletAsync(client, offer.Blogger)));
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Refund_returns_the_addon_together_with_the_order()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, 500_000);
        var orderId = await AcceptedAsync(client, company, offer);
        var addon = await OfferedAsync(client, company, orderId, 100_000);
        Assert.Equal(HttpStatusCode.OK, (await AnswerAsync(client, offer.Blogger, orderId, addon, "accept")).StatusCode);

        await ShiftAsync(api, orderId, publishOn: TashkentToday().AddDays(-1));
        await ActAsync(client, company, orderId, "cancel", new { reason = "Пост не вышел" });
        Assert.Equal(Sums(1_000_000), Available(await WalletAsync(client, company)));
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Without_money_nothing_changes()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 600_000);
        var offer = await BloggerAsync(client, 500_000);
        var orderId = await AcceptedAsync(client, company, offer);

        Assert.Equal("payments.insufficient_funds", await CodeAsync(await OfferAsync(client, company, orderId, 200_000)));
        var fromBlogger = await OfferedAsync(client, offer.Blogger, orderId, 200_000);
        Assert.Equal("payments.insufficient_funds", await CodeAsync(await AnswerAsync(client, company, orderId, fromBlogger, "accept")));

        // На два допа по отдельности денег хватало, на оба вместе — нет: блогеру говорим, что дело не в нём.
        var first = await OfferedAsync(client, company, orderId, 100_000);
        var second = await OfferedAsync(client, company, orderId, 50_000);
        Assert.Equal(HttpStatusCode.OK, (await AnswerAsync(client, offer.Blogger, orderId, first, "accept")).StatusCode);
        Assert.Equal("addon.customer_has_no_money", await CodeAsync(await AnswerAsync(client, offer.Blogger, orderId, second, "accept")));

        var order = await OrderAsync(client, company, orderId);
        Assert.Equal((Sums(600_000), "offered"), (PriceOf(order), StateOf(order, second)));
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Answers_at_the_same_time_and_the_post_link_never_double_the_money()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 2_000_000);
        var offer = await BloggerAsync(client, 500_000);
        var orderId = await AcceptedAsync(client, company, offer);

        var raced = await OfferedAsync(client, offer.Blogger, orderId, 100_000);
        await Task.WhenAll(
            AnswerAsync(client, company, orderId, raced, "accept"),
            AnswerAsync(client, company, orderId, raced, "accept"),
            AnswerAsync(client, offer.Blogger, orderId, raced, "withdraw"));
        var after = await OrderAsync(client, company, orderId);
        var taken = StateOf(after, raced) == "accepted" ? 100_000 : 0;
        Assert.Equal(Sums(500_000 + taken), PriceOf(after));
        Assert.Equal(Sums(1_500_000 - taken), Available(await WalletAsync(client, company)));

        // Ссылка на пост и согласие одновременно: доп либо успел целиком, либо закрылся.
        var late = await OfferedAsync(client, offer.Blogger, orderId, 200_000);
        await ShiftAsync(api, orderId, publishOn: TashkentToday());
        await Task.WhenAll(
            AnswerAsync(client, company, orderId, late, "accept"),
            client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/publish", offer.Blogger.Token, new { url = Post }));
        after = await OrderAsync(client, company, orderId);
        Assert.Equal("published", after.GetProperty("status").GetString());
        Assert.Contains(StateOf(after, late), new[] { "accepted", "lapsed" });
        taken += StateOf(after, late) == "accepted" ? 200_000 : 0;
        Assert.Equal(Sums(500_000 + taken), PriceOf(after));
        Assert.Equal(Sums(1_500_000 - taken), Available(await WalletAsync(client, company)));
        Assert.Equal("addon.wrong_order_status", await CodeAsync(await OfferAsync(client, company, orderId, 10_000)));
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Declined_withdrawn_repeated_strangers_and_limits()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var stranger = await CompanyAsync(client);
        var offer = await BloggerAsync(client, 500_000);
        var orderId = await PlaceOrderAsync(client, company, offer);
        Assert.Equal("addon.wrong_order_status", await CodeAsync(await OfferAsync(client, offer.Blogger, orderId, 10_000)));
        await ActAsync(client, offer.Blogger, orderId, "accept");

        Assert.Equal(HttpStatusCode.NotFound, (await OfferAsync(client, stranger, orderId, 10_000)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await OfferAsync(client, offer.Blogger, orderId, 0)).StatusCode);

        var key = Guid.NewGuid();
        await OfferAsync(client, offer.Blogger, orderId, 10_000, requestId: key);
        var once = await JsonAsync(await OfferAsync(client, offer.Blogger, orderId, 10_000, requestId: key));
        var declined = Assert.Single(once.GetProperty("addons").EnumerateArray()).GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.NotFound, (await AnswerAsync(client, stranger, orderId, declined, "accept")).StatusCode);
        Assert.Equal("addon.not_yours", await CodeAsync(await AnswerAsync(client, company, orderId, declined, "withdraw")));
        Assert.Equal("declined", StateOf(await JsonAsync(await AnswerAsync(client, company, orderId, declined, "decline")), declined));
        Assert.Equal("addon.already_answered", await CodeAsync(await AnswerAsync(client, company, orderId, declined, "accept")));
        Assert.Equal(Sums(500_000), PriceOf(await OrderAsync(client, company, orderId)));

        for (var i = 0; i < 5; i++)
        {
            await OfferedAsync(client, offer.Blogger, orderId, 10_000);
        }

        Assert.Equal("addon.too_many_open", await CodeAsync(await OfferAsync(client, offer.Blogger, orderId, 10_000)));
    }

    private static Task<HttpResponseMessage> PersonalAsync(AuthClient client, BloggerOffer from, string customerId, long sums) =>
        client.SendAsync(HttpMethod.Put, "/api/blogger/personal-prices", from.Blogger.Token, new { customerProfileId = customerId, channelId = from.ChannelId, format = "post", price = Amount(sums) });

    private static async Task<JsonElement> MyPricesAsync(AuthClient client, Party who, BloggerOffer from) =>
        await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/my-prices/{from.ProfileId}", who.Token));

    [Fact]
    public async Task Personal_price_works_for_one_customer_and_only_while_it_is_lower()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var regular = await CompanyAsync(client, topUpSums: 2_000_000);
        var other = await CompanyAsync(client);
        // Часть цены в прайсе — наличными: в персональной цене её нет, всё через сайт.
        var offer = await BloggerAsync(client, 500_000, cashSums: 200_000);
        var orderId = await AcceptedAsync(client, regular, offer);
        var customerId = (await OrderAsync(client, regular, orderId)).GetProperty("companyProfileId").GetString()!;
        Assert.Equal("personal_price.not_customer", await CodeAsync(await PersonalAsync(client, offer, customerId, 400_000)));

        await PublishAsync(api, client, offer, orderId);
        await ActAsync(client, regular, orderId, "confirm");
        Assert.Equal(HttpStatusCode.BadRequest, (await PersonalAsync(client, offer, customerId, 500_000)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PersonalAsync(client, offer, customerId, 12_000)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PersonalAsync(client, offer, customerId, 450_000)).StatusCode);
        var set = await JsonAsync(await PersonalAsync(client, offer, customerId, 400_000));
        Assert.True(set.GetProperty("active").GetBoolean());

        Assert.Equal(Sums(400_000), Assert.Single((await MyPricesAsync(client, regular, offer)).EnumerateArray()).GetProperty("price").GetProperty("amount").GetString());
        Assert.Empty((await MyPricesAsync(client, other, offer)).EnumerateArray());

        var day = offer.FreeDay.AddDays(1);
        var free = await client.SendAsync(HttpMethod.Put, "/api/blogger/availability", offer.Blogger.Token, new { ranges = new[] { new { from = day.ToString("yyyy-MM-dd"), to = day.ToString("yyyy-MM-dd") } } });
        Assert.Equal(HttpStatusCode.OK, free.StatusCode);
        var mine = await JsonAsync(await MoneyTestKit.OrderAsync(client, regular, offer, day: day));
        Assert.Equal((Sums(400_000), JsonValueKind.Null), (PriceOf(mine), mine.GetProperty("cashPart").ValueKind));
        var theirs = await JsonAsync(await MoneyTestKit.OrderAsync(client, other, offer, day: day));
        Assert.Equal(Sums(500_000), PriceOf(theirs));

        // Чужую цену не убрать; свою — можно, и дальше действует прайс.
        var stranger = await BloggerAsync(client, 500_000);
        var priceId = set.GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Delete, $"/api/blogger/personal-prices/{priceId}", stranger.Blogger.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(HttpMethod.Delete, $"/api/blogger/personal-prices/{priceId}", offer.Blogger.Token)).StatusCode);
        Assert.Empty((await MyPricesAsync(client, regular, offer)).EnumerateArray());
        Assert.Equal(Sums(400_000), PriceOf(await OrderAsync(client, regular, mine.GetProperty("id").GetString()!)));
    }
}
