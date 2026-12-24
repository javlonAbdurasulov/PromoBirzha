using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PromoBirzha.Infrastructure.Persistence;
using static PromoBirzha.Api.IntegrationTests.MoneyTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Предложения компаний блогерам (ADR 0039). Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class OffersTests(PostgresFixture postgres)
{
    private static object Body(string profileId, string kind = "ambassador", Guid? requestId = null, object? budget = null) => new
    {
        requestId = requestId ?? Guid.NewGuid(),
        bloggerProfileId = profileId,
        kind,
        title = "Лицо кофейни на полгода",
        text = "Ищем блогера, который будет бывать у нас и рассказывать о новинках.",
        budget,
    };

    private static Task<HttpResponseMessage> CreateAsync(AuthClient client, Party company, object body) =>
        client.SendAsync(HttpMethod.Post, "/api/offers", company.Token, body);

    private static async Task<string> SentAsync(AuthClient client, Party company, BloggerOffer to)
    {
        var response = await CreateAsync(client, company, Body(to.ProfileId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("id").GetString()!;
    }

    private static Task<HttpResponseMessage> PostAsync(AuthClient client, Party who, string offerId, string action, object? body = null) =>
        client.SendAsync(HttpMethod.Post, $"/api/offers/{offerId}/{action}", who.Token, body);

    private static async Task<JsonElement> GetAsync(AuthClient client, Party who, string offerId) =>
        await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/offers/{offerId}", who.Token));

    private static async Task<int> CountAsync(AuthClient client, Party who) =>
        (await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/offers", who.Token))).GetArrayLength();

    private static async Task<string> CodeAsync(HttpResponseMessage response) => (await AuthClient.ReadProblemAsync(response)).Code;

    private static bool IsNull(JsonElement element, string party, string name) => element.GetProperty(party).GetProperty(name).ValueKind == JsonValueKind.Null;

    private static async Task DbAsync(ApiFactory api, Func<AppDbContext, Task> action)
    {
        await using var scope = api.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    [Fact]
    public async Task Phones_and_chat_open_only_after_the_blogger_is_interested_and_close_again()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var offer = await BloggerAsync(client, 1_000_000);
        var id = await SentAsync(client, company, offer);

        var received = await GetAsync(client, offer.Blogger, id);
        Assert.True(received.GetProperty("isNew").GetBoolean());
        Assert.True(IsNull(received, "company", "phone"));
        Assert.Equal("offer.chat_closed", await CodeAsync(await PostAsync(client, company, id, "messages", new { clientId = Guid.NewGuid(), text = "Ау" })));

        var talk = await JsonAsync(await PostAsync(client, offer.Blogger, id, "interested"));
        Assert.Equal("interested", talk.GetProperty("state").GetString());
        Assert.False(IsNull(talk, "company", "phone"));

        // Повтор отправки после обрыва связи не создаёт второе сообщение.
        var message = new { clientId = Guid.NewGuid(), text = "Когда удобно созвониться?" };
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, company, id, "messages", message)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, company, id, "messages", message)).StatusCode);
        Assert.Equal(1, (await GetAsync(client, offer.Blogger, id)).GetProperty("unread").GetInt32());
        Assert.Equal(0, (await GetAsync(client, company, id)).GetProperty("unread").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(client, offer.Blogger, id, "read")).StatusCode);
        Assert.Equal(0, (await GetAsync(client, offer.Blogger, id)).GetProperty("unread").GetInt32());

        var closed = await JsonAsync(await PostAsync(client, offer.Blogger, id, "close"));
        Assert.Equal("closed", closed.GetProperty("state").GetString());
        Assert.True(IsNull(closed, "company", "phone"));
        Assert.Equal("offer.chat_closed", await CodeAsync(await PostAsync(client, company, id, "messages", new { clientId = Guid.NewGuid(), text = "Ау" })));
        var history = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/offers/{id}/messages", company.Token));
        Assert.Equal("company", Assert.Single(history.EnumerateArray().ToArray()).GetProperty("side").GetString());
    }

    [Fact]
    public async Task Company_cannot_flood_one_blogger_or_many()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var first = await BloggerAsync(client, 1_000_000);
        var second = await BloggerAsync(client, 1_000_000);

        // Повтор того же запроса — то же предложение, а не ошибка.
        var body = Body(first.ProfileId, requestId: Guid.NewGuid());
        var one = (await JsonAsync(await CreateAsync(client, company, body))).GetProperty("id").GetString()!;
        Assert.Equal(one, (await JsonAsync(await CreateAsync(client, company, body))).GetProperty("id").GetString());

        // Отказ не даёт права написать снова на следующий день.
        await PostAsync(client, first.Blogger, one, "decline", new { reason = "Не моя тема" });
        Assert.Equal("Не моя тема", (await GetAsync(client, company, one)).GetProperty("declineReason").GetString());
        Assert.Equal("offer.too_soon", await CodeAsync(await CreateAsync(client, company, Body(first.ProfileId))));

        var guid = Guid.Parse(one);
        await DbAsync(api, db => db.Offers.Where(o => o.Id == guid).ExecuteUpdateAsync(s => s.SetProperty(o => o.CreatedAt, DateTimeOffset.UtcNow.AddDays(-31))));
        for (var i = 0; i < 10; i++)
        {
            await SentAsync(client, company, first);
            await DbAsync(api, db => db.Offers.Where(o => o.Id != guid && o.BloggerProfileId == Guid.Parse(first.ProfileId))
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.BloggerUserId, o => o.CompanyUserId)));
        }

        Assert.Equal("offer.daily_limit", await CodeAsync(await CreateAsync(client, company, Body(second.ProfileId))));
    }

    [Fact]
    public async Task Withdrawn_offer_disappears_for_the_blogger_and_strangers_see_nothing()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var stranger = await CompanyAsync(client);
        var offer = await BloggerAsync(client, 1_000_000);
        var id = await SentAsync(client, company, offer);

        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Get, $"/api/offers/{id}", stranger.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Get, $"/api/offers/{id}/messages", stranger.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(client, stranger, id, "withdraw")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(client, company, id, "interested")).StatusCode);
        Assert.Equal(1, await CountAsync(client, offer.Blogger));

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, company, id, "withdraw")).StatusCode);
        Assert.Equal(0, await CountAsync(client, offer.Blogger));
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(client, offer.Blogger, id, "interested")).StatusCode);
        Assert.Equal(1, await CountAsync(client, company));
    }

    [Fact]
    public async Task Late_answer_and_wrong_fields_are_refused_with_a_reason()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var offer = await BloggerAsync(client, 1_000_000);

        Assert.Equal(HttpStatusCode.BadRequest, (await CreateAsync(client, company, Body(offer.ProfileId, budget: Amount(0)))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await CreateAsync(client, company, Body(Guid.NewGuid().ToString()))).StatusCode);

        var id = await SentAsync(client, company, offer);
        var guid = Guid.Parse(id);
        await DbAsync(api, db => db.Offers.Where(o => o.Id == guid).ExecuteUpdateAsync(s => s.SetProperty(o => o.RespondBy, DateTimeOffset.UtcNow.AddMinutes(-1))));
        Assert.Equal("expired", (await GetAsync(client, offer.Blogger, id)).GetProperty("state").GetString());
        Assert.Equal("offer.changed", await CodeAsync(await PostAsync(client, offer.Blogger, id, "interested")));
    }
}
