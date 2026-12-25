using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Persistence;
using static PromoBirzha.Api.IntegrationTests.MoneyTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Задания: отклики со своей ценой, выбор блогера и деньги за него (ADR 0036). Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class TasksTests(PostgresFixture postgres)
{
    private static object Task(int bloggers = 2, long budget = 3_000_000, int days = 10, Guid? requestId = null, string platform = "telegram", string topic = "food") => new
    {
        requestId = requestId ?? Guid.NewGuid(),
        title = "Открываем кафе в Ташкенте",
        brief = "Расскажите подписчикам об открытии кафе на Чиланзаре, покажите меню.",
        topic,
        platform,
        format = "post",
        bloggersNeeded = bloggers,
        budget = Amount(budget),
        publishBy = TashkentToday().AddDays(days).ToString("yyyy-MM-dd"),
        keepDays = 7,
    };

    private static async Task<string> CreateAsync(AuthClient client, Party company, int bloggers = 2, long budget = 3_000_000)
    {
        var response = await client.SendAsync(HttpMethod.Post, "/api/tasks", company.Token, Task(bloggers, budget));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("id").GetString()!;
    }

    /// <summary>Блогер с подтверждённой площадкой. Прайс у него дороже отклика: видно, что в заказ идёт цена отклика.</summary>
    private static async Task<BloggerOffer> VerifiedBloggerAsync(ApiFactory api, AuthClient client)
    {
        var offer = await BloggerAsync(client, 5_000_000);
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var id = Guid.Parse(offer.ChannelId);
        await db.BloggerChannels.Where(c => c.Id == id).ExecuteUpdateAsync(s => s.SetProperty(c => c.OwnershipStatus, OwnershipStatus.Verified));
        return offer;
    }

    private static Task<HttpResponseMessage> ReplyAsync(AuthClient client, BloggerOffer offer, string taskId, long price, DateOnly? day = null, string? message = null) =>
        client.SendAsync(HttpMethod.Put, $"/api/tasks/{taskId}/my-reply", offer.Blogger.Token, new
        {
            channelId = offer.ChannelId,
            price = Amount(price),
            publishOn = (day ?? offer.FreeDay).ToString("yyyy-MM-dd"),
            message,
        });

    private static async Task<List<JsonElement>> RepliesAsync(AuthClient client, Party company, string taskId) =>
        (await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/tasks/{taskId}/replies", company.Token))).EnumerateArray().ToList();

    private static Task<HttpResponseMessage> ChooseAsync(AuthClient client, Party company, string taskId, string replyId) =>
        client.SendAsync(HttpMethod.Post, $"/api/tasks/{taskId}/replies/{replyId}/choose", company.Token);

    private static string Id(JsonElement element) => element.GetProperty("id").GetString()!;

    [Fact]
    public async Task Chosen_reply_becomes_a_paid_order_at_the_bloggers_price_and_fills_the_task()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 2_000_000);
        var first = await VerifiedBloggerAsync(api, client);
        var second = await VerifiedBloggerAsync(api, client);
        var taskId = await CreateAsync(client, company, bloggers: 1);

        Assert.Equal(HttpStatusCode.OK, (await ReplyAsync(client, first, taskId, 600_000, message: "Живу рядом, сниму открытие.")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ReplyAsync(client, second, taskId, 700_000)).StatusCode);
        Assert.Contains(api.Emails.To(company.Email), m => m.Subject.StartsWith("Новый отклик: @", StringComparison.Ordinal));

        var replies = await RepliesAsync(client, company, taskId);
        Assert.Equal(2, replies.Count);
        var chosen = replies.Single(r => r.GetProperty("blogger").GetProperty("profileId").GetString() == first.ProfileId);
        Assert.Equal("Живу рядом, сниму открытие.", chosen.GetProperty("message").GetString());

        var response = await ChooseAsync(client, company, taskId, Id(chosen));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var order = await JsonAsync(response);
        Assert.Equal("accepted", order.GetProperty("status").GetString());
        Assert.Equal(Sums(600_000), order.GetProperty("price").GetProperty("amount").GetString());
        Assert.Equal(taskId, order.GetProperty("taskId").GetString());
        Assert.Equal(7, order.GetProperty("keepDays").GetInt32());
        Assert.Equal(Sums(1_400_000), Available(await WalletAsync(client, company)));
        Assert.Equal(Sums(600_000), InOrders(await WalletAsync(client, company)));
        Assert.Contains(api.Emails.To(first.Blogger.Email), m => m.Subject == "Вас выбрали: Kofe Lab");
        Assert.Contains(api.Emails.To(second.Blogger.Email), m => m.Subject == "По вашему отклику решили не продолжать");

        // Повтор — тот же заказ и те же деньги.
        var again = await ChooseAsync(client, company, taskId, Id(chosen));
        Assert.Equal(Id(order), Id(await JsonAsync(again)));
        Assert.Equal(Sums(1_400_000), Available(await WalletAsync(client, company)));

        var task = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/tasks/{taskId}", second.Blogger.Token));
        Assert.Equal("filled", task.GetProperty("state").GetString());
        Assert.Equal("declined", task.GetProperty("myReply").GetProperty("state").GetString());
        var late = await ChooseAsync(client, company, taskId, Id(replies.Single(r => Id(r) != Id(chosen))));
        Assert.Equal("task.not_open", (await AuthClient.ReadProblemAsync(late)).Code);

        // Дальше — обычный заказ: пост, подтверждение, выплата за вычетом сбора.
        await ShiftAsync(api, Id(order), publishOn: TashkentToday());
        await ActAsync(client, first.Blogger, Id(order), "publish", new { url = "https://t.me/somechannel/45" });
        await ActAsync(client, company, Id(order), "confirm");
        Assert.Equal(Sums(600_000 - FeeSums), Available(await WalletAsync(client, first.Blogger)));
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Without_money_the_order_waits_for_payment_and_an_unpaid_one_frees_the_place()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var offer = await VerifiedBloggerAsync(api, client);
        var taskId = await CreateAsync(client, company, bloggers: 2);
        await ReplyAsync(client, offer, taskId, 600_000);

        var order = await JsonAsync(await ChooseAsync(client, company, taskId, Id(Assert.Single(await RepliesAsync(client, company, taskId)))));
        Assert.Equal("awaitingPayment", order.GetProperty("status").GetString());
        Assert.Equal(1, (await TaskAsync(client, company, taskId)).GetProperty("bloggersChosen").GetInt32());

        await ShiftAsync(api, Id(order), payTimeOver: true);
        await SweepAsync(api);
        var task = await TaskAsync(client, company, taskId);
        Assert.Equal(0, task.GetProperty("bloggersChosen").GetInt32());
        Assert.Equal("open", task.GetProperty("state").GetString());
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task A_format_outside_the_price_list_can_be_paid_later()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var offer = await VerifiedBloggerAsync(api, client);
        var cleared = await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{offer.ChannelId}/prices", offer.Blogger.Token, new { prices = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);

        var taskId = await CreateAsync(client, company);
        Assert.Equal(HttpStatusCode.OK, (await ReplyAsync(client, offer, taskId, 600_000)).StatusCode);
        var order = await JsonAsync(await ChooseAsync(client, company, taskId, Id(Assert.Single(await RepliesAsync(client, company, taskId)))));
        await TopUpAsync(client, company, 600_000);
        Assert.Equal("accepted", (await ActAsync(client, company, Id(order), "pay")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Two_choices_for_the_last_place_do_not_both_pass()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 3_000_000);
        var first = await VerifiedBloggerAsync(api, client);
        var second = await VerifiedBloggerAsync(api, client);
        var taskId = await CreateAsync(client, company, bloggers: 1);
        await ReplyAsync(client, first, taskId, 600_000);
        await ReplyAsync(client, second, taskId, 600_000);
        var replies = await RepliesAsync(client, company, taskId);

        var results = await System.Threading.Tasks.Task.WhenAll(replies.Select(r => ChooseAsync(client, company, taskId, Id(r))));

        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(Sums(600_000), InOrders(await WalletAsync(client, company)));
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Bloggers_do_not_see_each_others_prices_and_strangers_do_not_manage_the_task()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var stranger = await CompanyAsync(client);
        var first = await VerifiedBloggerAsync(api, client);
        var second = await VerifiedBloggerAsync(api, client);
        var taskId = await CreateAsync(client, company);
        await ReplyAsync(client, first, taskId, 612_345);
        var replyId = Id(Assert.Single(await RepliesAsync(client, company, taskId)));

        var seen = await (await client.SendAsync(HttpMethod.Get, $"/api/tasks/{taskId}", second.Blogger.Token)).Content.ReadAsStringAsync();
        Assert.DoesNotContain(Sums(612_345), seen, StringComparison.Ordinal);
        Assert.DoesNotContain("998901234567", seen, StringComparison.Ordinal);
        Assert.Equal(1, JsonDocument.Parse(seen).RootElement.GetProperty("replies").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(HttpMethod.Get, $"/api/tasks/{taskId}/replies", second.Blogger.Token)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Get, $"/api/tasks/{taskId}", stranger.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Get, $"/api/tasks/{taskId}/replies", stranger.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Post, $"/api/tasks/{taskId}/close", stranger.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ChooseAsync(client, stranger, taskId, replyId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Post, $"/api/tasks/{taskId}/replies/{replyId}/decline", stranger.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(HttpMethod.Post, "/api/tasks", first.Blogger.Token, Task())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.Http.GetAsync("/api/tasks")).StatusCode);
    }

    [Fact]
    public async Task Reply_needs_a_verified_channel_a_free_day_and_a_sane_price()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var taskId = await CreateAsync(client, company, budget: 1_000_000);

        var unverified = await BloggerAsync(client, 500_000);
        Assert.Equal("task.channel_not_verified", (await AuthClient.ReadProblemAsync(await ReplyAsync(client, unverified, taskId, 500_000))).Code);

        var offer = await VerifiedBloggerAsync(api, client);
        Assert.Equal(HttpStatusCode.BadRequest, (await ReplyAsync(client, offer, taskId, FeeSums)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ReplyAsync(client, offer, taskId, 1_000_001)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ReplyAsync(client, offer, taskId, 500_000, offer.FreeDay.AddDays(3))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ReplyAsync(client, offer, taskId, 500_000, TashkentToday().AddDays(11))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await ReplyAsync(client, offer, taskId, 500_000)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ReplyAsync(client, offer, taskId, 450_000)).StatusCode);
        var only = Assert.Single(await RepliesAsync(client, company, taskId));
        Assert.Equal(Sums(450_000), only.GetProperty("price").GetProperty("amount").GetString());

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(HttpMethod.Delete, $"/api/tasks/{taskId}/my-reply", offer.Blogger.Token)).StatusCode);
        Assert.Empty(await RepliesAsync(client, company, taskId));
        Assert.Equal("task.reply_decided", (await AuthClient.ReadProblemAsync(await ChooseAsync(client, company, taskId, Id(only)))).Code);
    }

    [Fact]
    public async Task Task_without_a_budget_lets_bloggers_name_any_price()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var offer = await VerifiedBloggerAsync(api, client);
        var created = await client.SendAsync(HttpMethod.Post, "/api/tasks", company.Token, new
        {
            requestId = Guid.NewGuid(),
            title = "Открываем кафе в Ташкенте",
            brief = "Расскажите подписчикам об открытии кафе на Чиланзаре, покажите меню.",
            topic = "food",
            platform = "telegram",
            format = "post",
            bloggersNeeded = 1,
            publishBy = TashkentToday().AddDays(10).ToString("yyyy-MM-dd"),
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var task = await JsonAsync(created);
        Assert.Equal(JsonValueKind.Null, task.GetProperty("budget").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await ReplyAsync(client, offer, task.GetProperty("id").GetString()!, 9_000_000)).StatusCode);
    }

    [Fact]
    public async Task New_replies_are_limited_per_day_but_changes_are_not()
    {
        await using var api = postgres.CreateApi(settings => settings["Orders:TaskRepliesPerDay"] = "2");
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var offer = await VerifiedBloggerAsync(api, client);
        var tasks = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            tasks.Add(await CreateAsync(client, company));
        }

        Assert.Equal(HttpStatusCode.OK, (await ReplyAsync(client, offer, tasks[0], 500_000)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ReplyAsync(client, offer, tasks[1], 500_000)).StatusCode);
        Assert.Equal("task.daily_limit", (await AuthClient.ReadProblemAsync(await ReplyAsync(client, offer, tasks[2], 500_000))).Code);
        Assert.Equal(HttpStatusCode.OK, (await ReplyAsync(client, offer, tasks[0], 400_000)).StatusCode);

        // Забрать отклик, чтобы освободить место в лимите, нельзя.
        await client.SendAsync(HttpMethod.Delete, $"/api/tasks/{tasks[1]}/my-reply", offer.Blogger.Token);
        Assert.Equal("task.daily_limit", (await AuthClient.ReadProblemAsync(await ReplyAsync(client, offer, tasks[2], 500_000))).Code);

        var feed = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/tasks", offer.Blogger.Token));
        Assert.Equal(0, feed.GetProperty("repliesLeftToday").GetInt32());
    }

    [Fact]
    public async Task Feed_shows_open_tasks_by_platform_and_topic_and_hides_closed_ones()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var offer = await VerifiedBloggerAsync(api, client);
        var pets = await client.SendAsync(HttpMethod.Post, "/api/tasks", company.Token, Task(platform: "youTube", topic: "pets"));
        // На YouTube постов нет — только видео.
        Assert.Equal(HttpStatusCode.BadRequest, pets.StatusCode);
        var created = await JsonAsync(await client.SendAsync(HttpMethod.Post, "/api/tasks", company.Token, Task(topic: "pets")));
        var other = await CreateAsync(client, company);

        async Task<List<string>> FeedAsync(string query)
        {
            var page = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/tasks" + query, offer.Blogger.Token));
            return page.GetProperty("items").EnumerateArray().Select(Id).ToList();
        }

        Assert.Contains(Id(created), await FeedAsync("?topic=pets&platform=telegram"));
        Assert.DoesNotContain(other, await FeedAsync("?topic=pets"));
        Assert.DoesNotContain(Id(created), await FeedAsync("?platform=instagram"));

        await ReplyAsync(client, offer, Id(created), 500_000);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(HttpMethod.Post, $"/api/tasks/{Id(created)}/close", company.Token)).StatusCode);
        Assert.DoesNotContain(Id(created), await FeedAsync("?topic=pets"));
        Assert.Equal("task.not_open", (await AuthClient.ReadProblemAsync(await ReplyAsync(client, offer, Id(created), 400_000))).Code);
        var replied = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/tasks/replied", offer.Blogger.Token));
        Assert.Equal("declined", Assert.Single(replied.EnumerateArray()).GetProperty("myReply").GetProperty("state").GetString());
    }

    [Fact]
    public async Task Company_needs_a_phone_repeats_are_the_same_task_and_open_tasks_are_limited()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var bare = await SignInAsync(client, "company");
        Assert.Equal("order.company_profile_required", (await AuthClient.ReadProblemAsync(await client.SendAsync(HttpMethod.Post, "/api/tasks", bare, Task()))).Code);

        var company = await CompanyAsync(client);
        var requestId = Guid.NewGuid();
        var one = await JsonAsync(await client.SendAsync(HttpMethod.Post, "/api/tasks", company.Token, Task(requestId: requestId)));
        var two = await JsonAsync(await client.SendAsync(HttpMethod.Post, "/api/tasks", company.Token, Task(requestId: requestId)));
        Assert.Equal(Id(one), Id(two));
        for (var i = 1; i < 10; i++)
        {
            await CreateAsync(client, company);
        }

        Assert.Equal("task.too_many_open", (await AuthClient.ReadProblemAsync(await client.SendAsync(HttpMethod.Post, "/api/tasks", company.Token, Task()))).Code);
        var tooCheap = await client.SendAsync(HttpMethod.Post, "/api/tasks", company.Token, Task(bloggers: 20, budget: 100_000));
        Assert.Equal(HttpStatusCode.BadRequest, tooCheap.StatusCode);
    }

    private static async Task<JsonElement> TaskAsync(AuthClient client, Party company, string taskId) =>
        await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/tasks/{taskId}", company.Token));
}
