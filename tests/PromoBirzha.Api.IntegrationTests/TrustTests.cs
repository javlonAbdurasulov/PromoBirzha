using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PromoBirzha.Infrastructure.Persistence;
using static PromoBirzha.Api.IntegrationTests.MoneyTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Переписка, споры и отзывы. После споров сумма всех счетов — по-прежнему ноль. Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class TrustTests(PostgresFixture postgres)
{
    private const string Reason = "Пост удалили через час после выхода, а договаривались на неделю.";

    /// <summary>Заказ, дошедший до «пост вышел»: деньги в эскроу, идёт время на проверку.</summary>
    private static async Task<(Party Company, BloggerOffer Offer, string OrderId)> PublishedAsync(ApiFactory api, AuthClient client, long price = 1_000_000)
    {
        var company = await CompanyAsync(client, topUpSums: price);
        var offer = await BloggerAsync(client, price);
        var orderId = await PlaceOrderAsync(client, company, offer);
        await ActAsync(client, offer.Blogger, orderId, "accept");
        await ShiftAsync(api, orderId, publishOn: TashkentToday());
        await ActAsync(client, offer.Blogger, orderId, "publish", new { url = "https://t.me/somechannel/42" });
        return (company, offer, orderId);
    }

    private static Task<HttpResponseMessage> SayAsync(AuthClient client, string token, string orderId, string text, Guid? clientId = null) =>
        client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/messages", token, new { clientId = clientId ?? Guid.NewGuid(), text });

    private static async Task<JsonElement> OrderAsync(AuthClient client, string token, string orderId) =>
        await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/orders/{orderId}", token));

    [Fact]
    public async Task Parties_talk_in_the_order_and_see_unread_messages()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, 1_000_000);
        var orderId = await PlaceOrderAsync(client, company, offer);

        var clientId = Guid.NewGuid();
        var first = await SayAsync(client, company.Token, orderId, "Здравствуйте! Логотип пришлём завтра.", clientId);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var again = await SayAsync(client, company.Token, orderId, "Здравствуйте! Логотип пришлём завтра.", clientId);
        Assert.Equal((await JsonAsync(first)).GetProperty("id").GetString(), (await JsonAsync(again)).GetProperty("id").GetString());

        Assert.Equal(0, (await OrderAsync(client, company.Token, orderId)).GetProperty("unreadMessages").GetInt32());
        Assert.Equal(1, (await OrderAsync(client, offer.Blogger.Token, orderId)).GetProperty("unreadMessages").GetInt32());

        var page = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/orders/{orderId}/messages", offer.Blogger.Token));
        var message = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal("company", message.GetProperty("side").GetString());
        Assert.False(page.GetProperty("hasMore").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/messages/read", offer.Blogger.Token)).StatusCode);
        Assert.Equal(0, (await OrderAsync(client, offer.Blogger.Token, orderId)).GetProperty("unreadMessages").GetInt32());

        Assert.Equal(HttpStatusCode.Created, (await SayAsync(client, offer.Blogger.Token, orderId, "Хорошо, жду.")).StatusCode);
        Assert.Equal(1, (await OrderAsync(client, company.Token, orderId)).GetProperty("unreadMessages").GetInt32());

        var empty = await SayAsync(client, company.Token, orderId, "   ");
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        var tooLong = await SayAsync(client, company.Token, orderId, new string('а', 2001));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [Fact]
    public async Task The_order_list_counts_unread_messages_for_each_order_and_keeps_closed_ones()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var offer = await BloggerAsync(client, 1_000_000);
        var talking = await CompanyAsync(client, topUpSums: 1_000_000);
        var quiet = await CompanyAsync(client, topUpSums: 1_000_000);
        var talked = await PlaceOrderAsync(client, talking, offer);
        var silent = await PlaceOrderAsync(client, quiet, offer);

        Assert.Equal(HttpStatusCode.Created, (await SayAsync(client, talking.Token, talked, "Здравствуйте!")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await SayAsync(client, talking.Token, talked, "Логотип пришлём завтра.")).StatusCode);
        await ActAsync(client, offer.Blogger, silent, "decline", new { reason = "В этот день уже есть интеграция." });

        async Task<int> UnreadAsync(string token, string orderId)
        {
            var list = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/orders", token));
            return list.EnumerateArray().Single(o => o.GetProperty("id").GetString() == orderId).GetProperty("unreadMessages").GetInt32();
        }

        Assert.Equal(2, await UnreadAsync(offer.Blogger.Token, talked));
        Assert.Equal(0, await UnreadAsync(offer.Blogger.Token, silent));
        Assert.Equal(0, await UnreadAsync(talking.Token, talked));

        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(HttpMethod.Post, $"/api/orders/{talked}/messages/read", offer.Blogger.Token)).StatusCode);
        Assert.Equal(0, await UnreadAsync(offer.Blogger.Token, talked));
        Assert.Equal(HttpStatusCode.Created, (await SayAsync(client, talking.Token, talked, "И ещё: ссылку дадим в переписке.")).StatusCode);
        Assert.Equal(1, await UnreadAsync(offer.Blogger.Token, talked));
    }

    [Fact]
    public async Task Strangers_do_not_read_the_chat_and_staff_writes_only_in_a_dispute()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var (company, offer, orderId) = await PublishedAsync(api, client);
        var stranger = await CompanyAsync(client);
        var admin = await AdminWithSecondFactorAsync(api, client);

        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Get, $"/api/orders/{orderId}/messages", stranger.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SayAsync(client, stranger.Token, orderId, "Привет")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(HttpMethod.Get, $"/api/orders/{orderId}/messages", admin)).StatusCode);
        var early = await SayAsync(client, admin, orderId, "Я модератор.");
        Assert.Equal(HttpStatusCode.Forbidden, early.StatusCode);
        Assert.Equal("order.chat_staff_only_in_dispute", (await AuthClient.ReadProblemAsync(early)).Code);

        await ActAsync(client, company, orderId, "dispute", new { reason = Reason });
        var staffMessage = await SayAsync(client, admin, orderId, "Пришлите, пожалуйста, скриншот поста.");
        Assert.Equal(HttpStatusCode.Created, staffMessage.StatusCode);
        Assert.Equal("staff", (await JsonAsync(staffMessage)).GetProperty("side").GetString());
        Assert.Equal(1, (await OrderAsync(client, offer.Blogger.Token, orderId)).GetProperty("unreadMessages").GetInt32());
    }

    [Fact]
    public async Task Dispute_freezes_the_money_and_the_moderator_pays_the_blogger()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var (company, offer, orderId) = await PublishedAsync(api, client);
        var admin = await AdminWithSecondFactorAsync(api, client);

        var shortReason = await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/dispute", company.Token, new { reason = "плохо" });
        Assert.Equal(HttpStatusCode.BadRequest, shortReason.StatusCode);
        // Спорит только заказчик; исполнителю этот заказ как заказчику «не найден» (ADR 0023).
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/dispute", offer.Blogger.Token, new { reason = Reason })).StatusCode);

        var disputed = await ActAsync(client, company, orderId, "dispute", new { reason = Reason });
        Assert.Equal("disputed", disputed.GetProperty("status").GetString());
        Assert.Equal(Reason, disputed.GetProperty("disputeReason").GetString());

        // Время на проверку прошло — автоплатёж спор не трогает.
        await ShiftAsync(api, orderId, confirmTimeOver: true);
        await SweepAsync(api);
        Assert.Equal("disputed", (await OrderAsync(client, company.Token, orderId)).GetProperty("status").GetString());
        Assert.Equal("0", Available(await WalletAsync(client, offer.Blogger)));

        var queue = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/admin/disputes", admin));
        Assert.Contains(queue.EnumerateArray(), o => o.GetProperty("id").GetString() == orderId);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(HttpMethod.Get, "/api/admin/disputes", company.Token)).StatusCode);

        var noComment = await client.SendAsync(HttpMethod.Post, $"/api/admin/disputes/{orderId}/resolve", admin, new { decision = "blogger", comment = "ok" });
        Assert.Equal(HttpStatusCode.BadRequest, noComment.StatusCode);

        var resolved = await JsonAsync(await client.SendAsync(HttpMethod.Post, $"/api/admin/disputes/{orderId}/resolve", admin, new
        {
            decision = "blogger",
            comment = "Пост провисел неделю, скриншоты блогера это подтверждают.",
        }));
        Assert.Equal("completed", resolved.GetProperty("status").GetString());
        Assert.Equal(Sums(988_000), Available(await WalletAsync(client, offer.Blogger)));
        Assert.Equal("0", InOrders(await WalletAsync(client, company)));

        var twice = await client.SendAsync(HttpMethod.Post, $"/api/admin/disputes/{orderId}/resolve", admin, new { decision = "company", comment = "Передумали, возвращаем." });
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
        Assert.Equal(Sums(988_000), Available(await WalletAsync(client, offer.Blogger)));

        Assert.True((await OrderAsync(client, company.Token, orderId)).GetProperty("canReview").GetBoolean());
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Moderator_returns_the_money_to_the_company()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var (company, offer, orderId) = await PublishedAsync(api, client);
        var admin = await AdminWithSecondFactorAsync(api, client);
        await ActAsync(client, company, orderId, "dispute", new { reason = Reason });

        var resolved = await JsonAsync(await client.SendAsync(HttpMethod.Post, $"/api/admin/disputes/{orderId}/resolve", admin, new
        {
            decision = "company",
            comment = "Пост удалён раньше срока, деньги возвращены компании.",
        }));

        Assert.Equal("refunded", resolved.GetProperty("status").GetString());
        Assert.Equal("Пост удалён раньше срока, деньги возвращены компании.", resolved.GetProperty("resolution").GetString());
        Assert.Equal(Sums(1_000_000), Available(await WalletAsync(client, company)));
        Assert.Equal("0", Available(await WalletAsync(client, offer.Blogger)));
        Assert.False((await OrderAsync(client, company.Token, orderId)).GetProperty("canReview").GetBoolean());

        var review = await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/review", company.Token, new { rating = 1, text = (string?)null });
        Assert.Equal("review.order_not_completed", (await AuthClient.ReadProblemAsync(review)).Code);
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Dispute_is_not_possible_after_the_check_time_or_before_the_post()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, 1_000_000);
        var orderId = await PlaceOrderAsync(client, company, offer);

        var tooEarly = await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/dispute", company.Token, new { reason = Reason });
        Assert.Equal(HttpStatusCode.Conflict, tooEarly.StatusCode);

        await ActAsync(client, offer.Blogger, orderId, "accept");
        await ShiftAsync(api, orderId, publishOn: TashkentToday());
        await ActAsync(client, offer.Blogger, orderId, "publish", new { url = "https://t.me/somechannel/43" });
        await ShiftAsync(api, orderId, confirmTimeOver: true);

        var late = await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/dispute", company.Token, new { reason = Reason });
        Assert.Equal("order.dispute_window_closed", (await AuthClient.ReadProblemAsync(late)).Code);
    }

    [Fact]
    public async Task Reviews_after_completion_show_up_in_the_profile_and_the_catalog()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var handle = "tr" + Guid.NewGuid().ToString("N")[..12];
        var company = await CompanyAsync(client, topUpSums: 2_000_000);
        var offer = await BloggerAsync(client, 1_000_000, handle);

        var before = await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{offer.ProfileId}"));
        Assert.Equal(JsonValueKind.Null, before.GetProperty("trust").GetProperty("rating").ValueKind);
        Assert.Equal(0, before.GetProperty("trust").GetProperty("reviews").GetInt32());

        var orderId = await PlaceOrderAsync(client, company, offer);
        var early = await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/review", company.Token, new { rating = 5, text = (string?)null });
        Assert.Equal("review.order_not_completed", (await AuthClient.ReadProblemAsync(early)).Code);

        await ActAsync(client, offer.Blogger, orderId, "accept");
        await ShiftAsync(api, orderId, publishOn: TashkentToday());
        await ActAsync(client, offer.Blogger, orderId, "publish", new { url = "https://t.me/somechannel/44" });
        await ActAsync(client, company, orderId, "confirm");

        var badRating = await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/review", company.Token, new { rating = 0, text = (string?)null });
        Assert.Equal(HttpStatusCode.BadRequest, badRating.StatusCode);

        var written = await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/review", company.Token, new { rating = 4, text = "Пост вышел вовремя, охват как обещали." });
        Assert.Equal(HttpStatusCode.Created, written.StatusCode);
        Assert.Equal("Kofe Lab", (await JsonAsync(written)).GetProperty("authorName").GetString());
        Assert.Contains(api.Emails.To(offer.Blogger.Email), m => m.Subject == "Новый отзыв" && m.Body.Contains("4 из 5", StringComparison.Ordinal));
        var twice = await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/review", company.Token, new { rating = 5, text = (string?)null });
        Assert.Equal("review.already_written", (await AuthClient.ReadProblemAsync(twice)).Code);

        var companyView = await OrderAsync(client, company.Token, orderId);
        Assert.True(companyView.GetProperty("reviewedByMe").GetBoolean());
        Assert.False(companyView.GetProperty("canReview").GetBoolean());

        // Блогер тоже оценивает компанию — это не влияет на его рейтинг.
        Assert.True((await OrderAsync(client, offer.Blogger.Token, orderId)).GetProperty("canReview").GetBoolean());
        Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/review", offer.Blogger.Token, new { rating = 2, text = (string?)null })).StatusCode);

        var profile = await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{offer.ProfileId}"));
        var trust = profile.GetProperty("trust");
        Assert.Equal(4.0m, trust.GetProperty("rating").GetDecimal());
        Assert.Equal(1, trust.GetProperty("reviews").GetInt32());
        Assert.Equal(1, trust.GetProperty("completedDeals").GetInt32());
        var latest = Assert.Single(profile.GetProperty("latestReviews").EnumerateArray());
        Assert.Equal("Пост вышел вовремя, охват как обещали.", latest.GetProperty("text").GetString());

        var reviews = await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{offer.ProfileId}/reviews"));
        Assert.Equal(1, reviews.GetProperty("total").GetInt32());

        var catalog = await JsonAsync(await client.Http.GetAsync("/api/catalog/bloggers?q=" + handle));
        var row = Assert.Single(catalog.GetProperty("items").EnumerateArray());
        Assert.Equal(4.0m, row.GetProperty("trust").GetProperty("rating").GetDecimal());
        Assert.Equal(1, row.GetProperty("trust").GetProperty("completedDeals").GetInt32());

        Assert.Equal(HttpStatusCode.NotFound, (await client.Http.GetAsync($"/api/bloggers/{Guid.NewGuid()}/reviews")).StatusCode);
    }

    [Fact]
    public async Task Company_page_shows_deals_and_blogger_reviews_without_private_details()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var (company, offer, orderId) = await PublishedAsync(api, client);
        var companyId = (await OrderAsync(client, offer.Blogger.Token, orderId)).GetProperty("companyProfileId").GetString();
        var requisites = await client.SendAsync(HttpMethod.Put, "/api/company/requisites", company.Token, new { legalName = "ООО Kofe Lab", tin = "309876543" });
        Assert.Equal(HttpStatusCode.OK, requisites.StatusCode);

        // До первой сделки: рейтинга нет, а не ноль.
        var before = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/companies/{companyId}", offer.Blogger.Token));
        Assert.Equal(JsonValueKind.Null, before.GetProperty("trust").GetProperty("rating").ValueKind);
        Assert.Equal(0, before.GetProperty("trust").GetProperty("completedDeals").GetInt32());

        await ActAsync(client, company, orderId, "confirm");
        Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/review", company.Token, new { rating = 2, text = "О блогере." })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/review", offer.Blogger.Token, new { rating = 5, text = "Понятная задача, ответили быстро." })).StatusCode);

        var response = await client.SendAsync(HttpMethod.Get, $"/api/companies/{companyId}", offer.Blogger.Token);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("998901234567", body, StringComparison.Ordinal);
        Assert.DoesNotContain("309876543", body, StringComparison.Ordinal);
        Assert.DoesNotContain("legalName", body, StringComparison.Ordinal);
        var page = JsonDocument.Parse(body).RootElement;
        Assert.Equal("Kofe Lab", page.GetProperty("name").GetString());
        Assert.Equal(5.0m, page.GetProperty("trust").GetProperty("rating").GetDecimal());
        Assert.Equal(1, page.GetProperty("trust").GetProperty("reviews").GetInt32());
        Assert.Equal(1, page.GetProperty("trust").GetProperty("completedDeals").GetInt32());
        var latest = Assert.Single(page.GetProperty("latestReviews").EnumerateArray());
        Assert.Equal("Понятная задача, ответили быстро.", latest.GetProperty("text").GetString());
        Assert.StartsWith("@", latest.GetProperty("authorName").GetString(), StringComparison.Ordinal);

        var reviews = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/companies/{companyId}/reviews", offer.Blogger.Token));
        Assert.Equal(1, reviews.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(HttpMethod.Get, $"/api/companies/{companyId}/reviews?page=0", offer.Blogger.Token)).StatusCode);
    }

    [Fact]
    public async Task Company_page_is_for_signed_in_users_and_disappears_with_the_account()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var (_, offer, orderId) = await PublishedAsync(api, client);
        var companyId = Guid.Parse((await OrderAsync(client, offer.Blogger.Token, orderId)).GetProperty("companyProfileId").GetString()!);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.Http.GetAsync($"/api/companies/{companyId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.Http.GetAsync($"/api/companies/{companyId}/reviews")).StatusCode);
        // Профиль блогера — не страница компании.
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Get, $"/api/companies/{offer.ProfileId}", offer.Blogger.Token)).StatusCode);

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userId = await db.CompanyProfiles.Where(p => p.Id == companyId).Select(p => p.UserId).SingleAsync();
            await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.DeletedAt, (DateTimeOffset?)DateTimeOffset.UtcNow));
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Get, $"/api/companies/{companyId}", offer.Blogger.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Get, $"/api/companies/{companyId}/reviews", offer.Blogger.Token)).StatusCode);
    }

    [Fact]
    public async Task Hub_delivers_new_messages_and_status_changes_to_the_other_side()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var (company, offer, orderId) = await PublishedAsync(api, client);
        var stranger = await CompanyAsync(client);

        await using var hub = Connect(api, offer.Blogger.Token);
        var message = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var changes = System.Threading.Channels.Channel.CreateUnbounded<Guid>();
        hub.On<JsonElement>("messageAdded", m => message.TrySetResult(m));
        hub.On<Guid>("orderChanged", id => changes.Writer.TryWrite(id));
        await hub.StartAsync();

        Assert.True(await hub.InvokeAsync<bool>("Watch", Guid.Parse(orderId)));

        await SayAsync(client, company.Token, orderId, "Пост вижу, спасибо!");
        var received = await message.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Пост вижу, спасибо!", received.GetProperty("text").GetString());
        Assert.Equal("company", received.GetProperty("side").GetString());

        // Сообщение тоже меняет заказ (счётчик непрочитанных) — дожидаемся смены статуса после подтверждения.
        await ActAsync(client, company, orderId, "confirm");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var notified = 0;
        while (await changes.Reader.WaitToReadAsync(timeout.Token))
        {
            Assert.True(changes.Reader.TryRead(out var id));
            Assert.Equal(orderId, id.ToString());
            if (++notified >= 2 && (await OrderAsync(client, offer.Blogger.Token, orderId)).GetProperty("status").GetString() == "completed")
            {
                break;
            }
        }

        await using var strangerHub = Connect(api, stranger.Token);
        await strangerHub.StartAsync();
        Assert.False(await strangerHub.InvokeAsync<bool>("Watch", Guid.Parse(orderId)));
    }

    private static HubConnection Connect(ApiFactory api, string token) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress, "hubs/orders"), options =>
            {
                options.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
                options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
            })
            .Build();
}
