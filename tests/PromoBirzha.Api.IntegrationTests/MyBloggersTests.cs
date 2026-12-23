using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PromoBirzha.Infrastructure.Persistence;
using static PromoBirzha.Api.IntegrationTests.MoneyTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>«Мои блогеры»: избранное и прошлые заказы (ADR 0037). Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class MyBloggersTests(PostgresFixture postgres)
{
    private static Task<HttpResponseMessage> SaveAsync(AuthClient client, Party who, string profileId) =>
        client.SendAsync(HttpMethod.Put, $"/api/my-bloggers/saved/{profileId}", who.Token);

    private static async Task<List<JsonElement>> ListAsync(AuthClient client, Party who, string path = "") =>
        (await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/my-bloggers" + path, who.Token))).EnumerateArray().ToList();

    [Fact]
    public async Task Saved_blogger_is_listed_with_price_and_date_only_for_the_one_who_saved()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var other = await CompanyAsync(client);
        var offer = await BloggerAsync(client, 700_000);

        Assert.Equal(HttpStatusCode.NoContent, (await SaveAsync(client, company, offer.ProfileId)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SaveAsync(client, company, offer.ProfileId)).StatusCode);

        var saved = Assert.Single(await ListAsync(client, company));
        Assert.Equal(offer.ProfileId, saved.GetProperty("profileId").GetString());
        Assert.Equal(Sums(700_000), saved.GetProperty("price").GetProperty("price").GetProperty("amount").GetString());
        Assert.Equal(offer.FreeDay.AddDays(-1).ToString("yyyy-MM-dd"), saved.GetProperty("nextFreeDate").GetString());
        Assert.NotEqual(JsonValueKind.Null, saved.GetProperty("savedAt").ValueKind);
        Assert.Equal(0, saved.GetProperty("dealsTogether").GetInt32());
        Assert.Equal(offer.ProfileId, Assert.Single(await ListAsync(client, company, "/saved")).GetString());
        Assert.Empty(await ListAsync(client, other));

        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(HttpMethod.Delete, $"/api/my-bloggers/saved/{offer.ProfileId}", company.Token)).StatusCode);
        Assert.Empty(await ListAsync(client, company));
    }

    [Fact]
    public async Task Completed_order_brings_the_blogger_to_the_list_with_the_last_order()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 3_000_000);
        var offer = await BloggerAsync(client, 1_000_000);
        var ids = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            var orderId = await PlaceOrderAsync(client, company, offer);
            ids.Add(orderId);
            await ActAsync(client, offer.Blogger, orderId, "accept");
            await ShiftAsync(api, orderId, publishOn: TashkentToday());
            await ActAsync(client, offer.Blogger, orderId, "publish", new { url = $"https://t.me/somechannel/{50 + i}" });
            await ActAsync(client, company, orderId, "confirm");
        }

        // Незавершённый заказ «мы работали вместе» не делает.
        var stranger = await BloggerAsync(client, 500_000);
        await PlaceOrderAsync(client, company, stranger);

        var worked = Assert.Single(await ListAsync(client, company));
        Assert.Equal(2, worked.GetProperty("dealsTogether").GetInt32());
        Assert.Equal(ids[1], worked.GetProperty("lastOrderId").GetString());
        Assert.Equal(JsonValueKind.Null, worked.GetProperty("savedAt").ValueKind);

        // По заказу повтор находит площадку.
        var order = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/orders/{ids[1]}", company.Token));
        Assert.Equal(offer.ChannelId, order.GetProperty("channelId").GetString());
    }

    [Fact]
    public async Task Own_missing_and_deleted_profiles_are_not_saved_and_guests_have_no_list()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var offer = await BloggerAsync(client, 700_000);

        Assert.Equal("saved.self", (await AuthClient.ReadProblemAsync(await SaveAsync(client, offer.Blogger, offer.ProfileId))).Code);
        Assert.Equal(HttpStatusCode.NotFound, (await SaveAsync(client, company, Guid.NewGuid().ToString())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.Http.GetAsync("/api/my-bloggers")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await SaveAsync(client, company, offer.ProfileId)).StatusCode);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var id = Guid.Parse(offer.ProfileId);
            var userId = await db.BloggerProfiles.Where(p => p.Id == id).Select(p => p.UserId).SingleAsync();
            await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.DeletedAt, (DateTimeOffset?)DateTimeOffset.UtcNow));
        }

        Assert.Empty(await ListAsync(client, company));
        Assert.Equal(HttpStatusCode.NotFound, (await SaveAsync(client, company, offer.ProfileId)).StatusCode);
    }
}
