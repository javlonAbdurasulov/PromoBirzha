using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Persistence;
using static PromoBirzha.Api.IntegrationTests.MoneyTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Предложения блогеров компаниям: торг и заказ по согласованной цене (ADR 0040). Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class PitchesTests(PostgresFixture postgres)
{
    private static async Task DbAsync(ApiFactory api, Func<AppDbContext, Task> action)
    {
        await using var scope = api.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    /// <summary>Блогер с подтверждённой площадкой. В прайсе дороже: видно, что в заказ идёт цена из торга.</summary>
    private static async Task<BloggerOffer> VerifiedAsync(ApiFactory api, AuthClient client)
    {
        var offer = await BloggerAsync(client, 5_000_000);
        var id = Guid.Parse(offer.ChannelId);
        await DbAsync(api, db => db.BloggerChannels.Where(c => c.Id == id).ExecuteUpdateAsync(s => s.SetProperty(c => c.OwnershipStatus, OwnershipStatus.Verified)));
        return offer;
    }

    private static async Task<string> CompanyProfileIdAsync(AuthClient client, Party company) =>
        (await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/company/profile", company.Token))).GetProperty("id").GetString()!;

    private static async Task<HttpResponseMessage> CreateAsync(AuthClient client, BloggerOffer from, Party company, long price = 1_500_000, Guid? requestId = null, DateOnly? day = null) =>
        await client.SendAsync(HttpMethod.Post, "/api/pitches", from.Blogger.Token, new
        {
            requestId = requestId ?? Guid.NewGuid(),
            companyProfileId = await CompanyProfileIdAsync(client, company),
            channelId = from.ChannelId,
            format = "post",
            title = "Обзор вашего нового меню",
            text = "Приду, попробую новинки и расскажу подписчикам, что понравилось.",
            price = Amount(price),
            publishOn = (day ?? from.FreeDay).ToString("yyyy-MM-dd"),
            keepDays = 7,
        });

    private static async Task<string> SentAsync(AuthClient client, BloggerOffer from, Party company, long price = 1_500_000)
    {
        var response = await CreateAsync(client, from, company, price);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("id").GetString()!;
    }

    private static Task<HttpResponseMessage> PostAsync(AuthClient client, Party who, string id, string action, object body) =>
        client.SendAsync(HttpMethod.Post, $"/api/pitches/{id}/{action}", who.Token, body);

    private static Task<HttpResponseMessage> CounterAsync(AuthClient client, Party who, string id, int round, long price, BloggerOffer offer) =>
        PostAsync(client, who, id, "counter", new { round, price = Amount(price), publishOn = offer.FreeDay.ToString("yyyy-MM-dd"), message = "Столько можем" });

    private static async Task<JsonElement> GetAsync(AuthClient client, Party who, string id) =>
        await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/pitches/{id}", who.Token));

    private static async Task<string> CodeAsync(HttpResponseMessage response) => (await AuthClient.ReadProblemAsync(response)).Code;

    [Fact]
    public async Task Bargain_ends_with_a_paid_order_at_the_last_named_price()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 2_000_000);
        var offer = await VerifiedAsync(api, client);
        var id = await SentAsync(client, offer, company);

        // Блогер не может согласиться сам с собой, компания называет свою цену.
        Assert.Equal("pitch.changed", await CodeAsync(await PostAsync(client, offer.Blogger, id, "accept", new { round = 1 })));
        var countered = await JsonAsync(await CounterAsync(client, company, id, 1, 1_200_000, offer));
        Assert.False(countered.GetProperty("myTurn").GetBoolean());
        Assert.Equal(Sums(2_000_000), Available(await WalletAsync(client, company)));

        // Страница компании со старыми условиями: ответить по ней уже нельзя.
        Assert.Equal("pitch.changed", await CodeAsync(await PostAsync(client, company, id, "accept", new { round = 1 })));

        var seen = await GetAsync(client, offer.Blogger, id);
        Assert.True(seen.GetProperty("myTurn").GetBoolean());
        Assert.Equal(["blogger", "company"], seen.GetProperty("history").EnumerateArray().Select(h => h.GetProperty("side").GetString()!));

        var order = await JsonAsync(await PostAsync(client, offer.Blogger, id, "accept", new { round = 2 }));
        Assert.Equal("accepted", order.GetProperty("status").GetString());
        Assert.Equal(Sums(1_200_000), order.GetProperty("price").GetProperty("amount").GetString());
        Assert.Equal(id, order.GetProperty("pitchId").GetString());
        Assert.Equal(Sums(800_000), Available(await WalletAsync(client, company)));

        // Повторное согласие — тот же заказ, второй раз деньги не замораживаются.
        var again = await JsonAsync(await PostAsync(client, offer.Blogger, id, "accept", new { round = 2 }));
        Assert.Equal(order.GetProperty("id").GetString(), again.GetProperty("id").GetString());
        Assert.Equal(Sums(800_000), Available(await WalletAsync(client, company)));
        Assert.Equal("accepted", (await GetAsync(client, company, id)).GetProperty("state").GetString());
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Without_money_the_order_waits_for_payment_and_can_be_paid_even_if_the_format_left_the_price_list()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var offer = await VerifiedAsync(api, client);
        var id = await SentAsync(client, offer, company, price: 700_000);

        var order = await JsonAsync(await PostAsync(client, company, id, "accept", new { round = 1 }));
        Assert.Equal("awaitingPayment", order.GetProperty("status").GetString());

        // Прайс блогера на эту сделку не влияет.
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{offer.ChannelId}/prices", offer.Blogger.Token, new { prices = Array.Empty<object>() })).StatusCode);
        await TopUpAsync(client, company, 700_000);
        var paid = await ActAsync(client, company, order.GetProperty("id").GetString()!, "pay");
        Assert.Equal("accepted", paid.GetProperty("status").GetString());
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Named_price_can_be_taken_back_before_the_other_side_agrees()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 2_000_000);
        var offer = await VerifiedAsync(api, client);
        var id = await SentAsync(client, offer, company);
        await CounterAsync(client, company, id, 1, 1_200_000, offer);

        var declined = await JsonAsync(await PostAsync(client, company, id, "decline", new { reason = "Передумали" }));
        Assert.Equal("company", declined.GetProperty("closedBy").GetString());
        Assert.Equal("pitch.changed", await CodeAsync(await PostAsync(client, offer.Blogger, id, "accept", new { round = 2 })));
        Assert.Equal(Sums(2_000_000), Available(await WalletAsync(client, company)));

        // После отказа тут же писать снова нельзя…
        Assert.Equal("pitch.too_soon", await CodeAsync(await CreateAsync(client, offer, company)));

        // …но если компания сама позвала и блогер ответил «Интересно», цену уже ждут.
        var talk = await JsonAsync(await client.SendAsync(HttpMethod.Post, "/api/offers", company.Token, new
        {
            requestId = Guid.NewGuid(),
            bloggerProfileId = offer.ProfileId,
            kind = "videoIntegration",
            title = "Рассказ в ролике",
            text = "Полминуты в ролике о завтраках, сценарий ваш.",
        }));
        await client.SendAsync(HttpMethod.Post, $"/api/offers/{talk.GetProperty("id").GetString()}/interested", offer.Blogger.Token);
        Assert.Equal(HttpStatusCode.Created, (await CreateAsync(client, offer, company)).StatusCode);
        Assert.Equal("pitch.already_open", await CodeAsync(await CreateAsync(client, offer, company)));
    }

    private static Task<HttpResponseMessage> AnswerOfferAsync(AuthClient client, BloggerOffer from, string companyId, string offerId, DateOnly? day = null) =>
        client.SendAsync(HttpMethod.Post, "/api/pitches", from.Blogger.Token, new
        {
            requestId = Guid.NewGuid(),
            companyProfileId = companyId,
            channelId = from.ChannelId,
            format = "post",
            price = Amount(1_000_000),
            publishOn = day?.ToString("yyyy-MM-dd"),
            message = "Цена вместе с монтажом",
            offerId,
        });

    [Theory]
    [InlineData("banner")]
    [InlineData("post")]
    public async Task Company_offer_without_a_price_is_answered_with_one_and_the_day_is_agreed_later(string kind)
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 2_000_000);
        var offer = await VerifiedAsync(api, client);
        var companyId = await CompanyProfileIdAsync(client, company);
        var asked = await JsonAsync(await client.SendAsync(HttpMethod.Post, "/api/offers", company.Token, new
        {
            requestId = Guid.NewGuid(),
            bloggerProfileId = offer.ProfileId,
            kind,
            title = "Баннер в шапке канала",
            text = "Картинку и ссылку пришлём сами, на один месяц.",
        }));
        var offerId = asked.GetProperty("id").GetString()!;

        var pitch = await JsonAsync(await AnswerOfferAsync(client, offer, companyId, offerId));
        var id = pitch.GetProperty("id").GetString()!;
        Assert.Equal("Баннер в шапке канала", pitch.GetProperty("title").GetString());
        Assert.Equal(JsonValueKind.Null, pitch.GetProperty("publishOn").ValueKind);

        // Назвал цену — значит, интересно: разговор открыт, компания видит, где цена.
        var talk = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/offers/{offerId}", company.Token));
        Assert.Equal("interested", talk.GetProperty("state").GetString());
        Assert.Equal(id, talk.GetProperty("pitchId").GetString());

        // Без дня заказа нет: компания выбирает день, блогер соглашается.
        Assert.Equal("pitch.day_required", await CodeAsync(await PostAsync(client, company, id, "accept", new { round = 1 })));
        Assert.Equal(HttpStatusCode.OK, (await CounterAsync(client, company, id, 1, 1_000_000, offer)).StatusCode);
        var order = await JsonAsync(await PostAsync(client, offer.Blogger, id, "accept", new { round = 2 }));
        Assert.Equal("accepted", order.GetProperty("status").GetString());
        Assert.Equal(offer.FreeDay.ToString("yyyy-MM-dd"), order.GetProperty("publishOn").GetString());

        // Чужое или уже закрытое предложение ценой не ответить.
        var stranger = await CompanyAsync(client);
        Assert.Equal("pitch.offer_gone", await CodeAsync(await AnswerOfferAsync(client, offer, await CompanyProfileIdAsync(client, stranger), offerId)));
        await client.SendAsync(HttpMethod.Post, $"/api/offers/{offerId}/close", company.Token);
        Assert.Equal("pitch.offer_gone", await CodeAsync(await AnswerOfferAsync(client, offer, companyId, offerId)));
    }

    [Fact]
    public async Task One_day_goes_to_one_of_two_companies_that_agree_at_the_same_time()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var first = await CompanyAsync(client, topUpSums: 2_000_000);
        var second = await CompanyAsync(client, topUpSums: 2_000_000);
        var third = await CompanyAsync(client);
        var offer = await VerifiedAsync(api, client);
        var a = await SentAsync(client, offer, first);
        var b = await SentAsync(client, offer, second);

        var answers = await Task.WhenAll(PostAsync(client, first, a, "accept", new { round = 1 }), PostAsync(client, second, b, "accept", new { round = 1 }));
        Assert.Single(answers, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal("order.day_not_free", await CodeAsync(answers.Single(r => r.StatusCode != HttpStatusCode.OK)));

        var firstWon = answers[0].StatusCode == HttpStatusCode.OK;
        var (loser, id) = firstWon ? (second, b) : (first, a);
        Assert.Equal(Sums(2_000_000), Available(await WalletAsync(client, loser)));
        Assert.True((await GetAsync(client, loser, id)).GetProperty("dayTaken").GetBoolean());

        // Занятый день не назвать ни в ответе, ни в новом предложении; без дня — можно.
        Assert.Equal(HttpStatusCode.BadRequest, (await CounterAsync(client, loser, id, 1, 1_200_000, offer)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateAsync(client, offer, third)).StatusCode);
        var open = await JsonAsync(await PostAsync(client, loser, id, "counter", new { round = 1, price = Amount(1_200_000) }));
        Assert.False(open.GetProperty("dayTaken").GetBoolean());
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Strangers_late_answers_and_unverified_channels_are_refused()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var stranger = await CompanyAsync(client);
        var unverified = await BloggerAsync(client, 1_000_000);
        Assert.Equal("pitch.channel_not_verified", await CodeAsync(await CreateAsync(client, unverified, company)));

        var offer = await VerifiedAsync(api, client);
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateAsync(client, offer, company, price: 5_000)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateAsync(client, offer, company, day: TashkentToday().AddDays(80))).StatusCode);

        var requestId = Guid.NewGuid();
        var id = (await JsonAsync(await CreateAsync(client, offer, company, requestId: requestId))).GetProperty("id").GetString()!;
        Assert.Equal(id, (await JsonAsync(await CreateAsync(client, offer, company, requestId: requestId))).GetProperty("id").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Get, $"/api/pitches/{id}", stranger.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(client, stranger, id, "accept", new { round = 1 })).StatusCode);

        var guid = Guid.Parse(id);
        await DbAsync(api, db => db.Pitches.Where(p => p.Id == guid).ExecuteUpdateAsync(s => s.SetProperty(p => p.RespondBy, DateTimeOffset.UtcNow.AddMinutes(-1))));
        Assert.Equal("expired", (await GetAsync(client, company, id)).GetProperty("state").GetString());
        Assert.Equal("pitch.changed", await CodeAsync(await PostAsync(client, company, id, "accept", new { round = 1 })));
    }

    [Fact]
    public async Task Two_answers_at_once_create_one_order()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 3_000_000);
        var offer = await VerifiedAsync(api, client);
        var id = await SentAsync(client, offer, company, price: 1_000_000);

        await Task.WhenAll(
            PostAsync(client, company, id, "accept", new { round = 1 }),
            PostAsync(client, company, id, "accept", new { round = 1 }),
            PostAsync(client, offer.Blogger, id, "decline", new { }));

        var pitch = await GetAsync(client, company, id);
        var accepted = pitch.GetProperty("state").GetString() == "accepted";
        Assert.Equal(Sums(accepted ? 2_000_000 : 3_000_000), Available(await WalletAsync(client, company)));
        var guid = Guid.Parse(id);
        await DbAsync(api, async db => Assert.Equal(accepted ? 1 : 0, await db.Orders.CountAsync(o => o.PitchId == guid)));
        await AssertLedgerBalancedAsync(api);
    }
}
