using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using static PromoBirzha.Api.IntegrationTests.MoneyTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>
/// Уведомления настоящим путём: изменение и событие сохраняются вместе (outbox), дальше RabbitMQ
/// и потребители — письмо, колокольчик, Telegram. Нужен Docker.
/// </summary>
[Collection(MessagingCollection.Name)]
[Trait("Category", "Docker")]
public sealed class NotificationsTests(MessagingFixture messaging)
{
    private static async Task<JsonElement> NotificationsAsync(AuthClient client, string token) =>
        await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/notifications", token));

    private static IEnumerable<JsonElement> Items(JsonElement page) => page.GetProperty("items").EnumerateArray();

    private static Task<JsonElement> WaitForNotificationsAsync(AuthClient client, string token, Func<JsonElement, bool> done, string what) =>
        Eventually.WaitAsync(() => NotificationsAsync(client, token), done, what);

    private static Task<HttpResponseMessage> SayAsync(AuthClient client, string token, string orderId, string text) =>
        client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/messages", token, new { clientId = Guid.NewGuid(), text });

    [Fact]
    public async Task Letters_go_through_the_queue_and_survive_a_failing_mail_server()
    {
        await using var api = messaging.CreateApi();
        var client = new AuthClient(api);

        // Письмо с подтверждением дошло через outbox → RabbitMQ → потребитель.
        var email = await client.RegisterConfirmedAsync();
        Assert.Empty(api.Emails.Messages);
        Assert.Single(api.Sent.To(email));

        // Почтовый сервер дважды недоступен — очередь повторяет, письмо всё равно приходит, и ровно одно.
        api.Sent.FailNext(2);
        Assert.Equal(HttpStatusCode.Accepted, (await client.Http.PostAsJsonAsync("/api/auth/forgot-password", new { email })).StatusCode);
        await Eventually.WaitAsync(() => api.Sent.To(email), letters => letters.Count == 2, "письмо о сбросе пароля после повторов");
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.Equal(2, api.Sent.To(email).Count);
    }

    [Fact]
    public async Task The_bell_shows_new_orders_live_and_marks_them_read()
    {
        await using var api = messaging.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, 1_000_000);

        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress, "hubs/orders"), options =>
            {
                options.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(offer.Blogger.Token);
                options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
            })
            .Build();
        var live = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<JsonElement>("notificationAdded", n => live.TrySetResult(n));
        await hub.StartAsync();

        var orderId = await PlaceOrderAsync(client, company, offer);

        var pushed = await live.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal("orders", pushed.GetProperty("kind").GetString());
        Assert.Equal($"orders/{orderId}", pushed.GetProperty("link").GetString());

        var page = await NotificationsAsync(client, offer.Blogger.Token);
        var item = Assert.Single(Items(page));
        Assert.Equal(1, page.GetProperty("unread").GetInt32());
        Assert.False(item.GetProperty("read").GetBoolean());
        Assert.False(page.GetProperty("hasMore").GetBoolean());

        // Чужие уведомления не видны и не отмечаются.
        Assert.Empty(Items(await NotificationsAsync(client, company.Token)));
        await client.SendAsync(HttpMethod.Post, "/api/notifications/read", company.Token, new { ids = new[] { item.GetProperty("id").GetString() } });
        Assert.Equal(1, (await NotificationsAsync(client, offer.Blogger.Token)).GetProperty("unread").GetInt32());

        var read = await client.SendAsync(HttpMethod.Post, "/api/notifications/read", offer.Blogger.Token, new { ids = (string[]?)null });
        Assert.Equal(HttpStatusCode.NoContent, read.StatusCode);
        page = await NotificationsAsync(client, offer.Blogger.Token);
        Assert.Equal(0, page.GetProperty("unread").GetInt32());
        Assert.True(Items(page).Single().GetProperty("read").GetBoolean());

        // Ответ блогера — уведомление компании.
        await ActAsync(client, offer.Blogger, orderId, "accept");
        await WaitForNotificationsAsync(client, company.Token, p => p.GetProperty("unread").GetInt32() == 1, "уведомление компании о принятом заказе");

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.Http.GetAsync("/api/notifications")).StatusCode);
    }

    [Fact]
    public async Task A_burst_of_chat_messages_makes_one_notification_until_it_is_read()
    {
        await using var api = messaging.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, 1_000_000);
        var orderId = await PlaceOrderAsync(client, company, offer);

        static int Messages(JsonElement page) => Items(page).Count(n => n.GetProperty("kind").GetString() == "messages");

        Assert.Equal(HttpStatusCode.Created, (await SayAsync(client, company.Token, orderId, "Здравствуйте! Логотип пришлём завтра.")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await SayAsync(client, company.Token, orderId, "И ещё текст для поста.")).StatusCode);
        await WaitForNotificationsAsync(client, offer.Blogger.Token, p => Messages(p) == 1, "уведомление о первом сообщении");

        await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/messages/read", offer.Blogger.Token);
        Assert.Equal(HttpStatusCode.Created, (await SayAsync(client, company.Token, orderId, "Получили?")).StatusCode);
        await WaitForNotificationsAsync(client, offer.Blogger.Token, p => Messages(p) == 2, "уведомление после прочтения");

        await Task.Delay(TimeSpan.FromSeconds(1));
        Assert.Equal(2, Messages(await NotificationsAsync(client, offer.Blogger.Token)));
    }

    [Fact]
    public async Task Settings_turn_off_letters_but_the_bell_still_rings()
    {
        await using var api = messaging.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, 1_000_000);

        var defaults = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/notifications/settings", offer.Blogger.Token));
        Assert.True(defaults.GetProperty("emailOrders").GetBoolean());
        Assert.False(defaults.GetProperty("emailMessages").GetBoolean());

        var saved = await JsonAsync(await client.SendAsync(HttpMethod.Put, "/api/notifications/settings", offer.Blogger.Token, new
        {
            emailOrders = false,
            emailMessages = false,
            emailMoney = true,
            telegramOrders = true,
            telegramMessages = false,
            telegramMoney = true,
        }));
        Assert.False(saved.GetProperty("emailOrders").GetBoolean());
        Assert.False(saved.GetProperty("telegramMessages").GetBoolean());

        var lettersBefore = api.Sent.To(offer.Blogger.Email).Count;
        await PlaceOrderAsync(client, company, offer);
        await WaitForNotificationsAsync(client, offer.Blogger.Token, p => p.GetProperty("unread").GetInt32() == 1, "уведомление о заказе");
        await Task.Delay(TimeSpan.FromSeconds(1));
        Assert.Equal(lettersBefore, api.Sent.To(offer.Blogger.Email).Count);
    }

    [Fact]
    public async Task Telegram_is_linked_by_a_one_time_code_and_unlinked_when_the_bot_is_blocked()
    {
        await using var api = messaging.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 2_000_000);
        var offer = await BloggerAsync(client, 1_000_000);
        const long chatId = 700_000_001;

        var status = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/notifications/telegram", offer.Blogger.Token));
        Assert.True(status.GetProperty("available").GetBoolean());
        Assert.False(status.GetProperty("linked").GetBoolean());

        var link = await JsonAsync(await client.SendAsync(HttpMethod.Post, "/api/notifications/telegram/link", offer.Blogger.Token));
        var url = link.GetProperty("url").GetString()!;
        Assert.StartsWith("https://t.me/promobirzha_test_bot?start=", url, StringComparison.Ordinal);
        var code = url[(url.IndexOf('=', StringComparison.Ordinal) + 1)..];

        var updateId = 0L;
        object Update(string text) => new
        {
            update_id = ++updateId,
            message = new { chat = new { id = chatId, type = "private" }, from = new { username = "dilnoza_k" }, text },
        };

        Task<HttpResponseMessage> Webhook(object update, string? secret)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/telegram/webhook") { Content = JsonContent.Create(update) };
            if (secret is not null)
            {
                request.Headers.Add("X-Telegram-Bot-Api-Secret-Token", secret);
            }

            return client.Http.SendAsync(request);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await Webhook(Update($"/start {code}"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Webhook(Update($"/start {code}"), "wrong-secret")).StatusCode);
        Assert.False((await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/notifications/telegram", offer.Blogger.Token))).GetProperty("linked").GetBoolean());

        Assert.Equal(HttpStatusCode.OK, (await Webhook(Update($"/start {code}"), MessagingFixture.WebhookSecret)).StatusCode);
        status = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/notifications/telegram", offer.Blogger.Token));
        Assert.True(status.GetProperty("linked").GetBoolean());
        Assert.Equal("dilnoza_k", status.GetProperty("username").GetString());
        Assert.StartsWith("Готово!", api.Telegram.To(chatId).Last(), StringComparison.Ordinal);

        // Код одноразовый.
        await Webhook(Update($"/start {code}"), MessagingFixture.WebhookSecret);
        Assert.Contains("использована", api.Telegram.To(chatId).Last(), StringComparison.Ordinal);

        var orderId = await PlaceOrderAsync(client, company, offer);
        var sent = await Eventually.WaitAsync(
            () => api.Telegram.To(chatId),
            messages => messages.Any(m => m.Contains($"orders/{orderId}", StringComparison.Ordinal)),
            "уведомление о заказе в Telegram");
        Assert.Contains(sent, m => m.StartsWith("Новая заявка", StringComparison.Ordinal));

        // Пользователь заблокировал бота: следующая отправка снимает привязку.
        api.Telegram.BlockedChats[chatId] = true;
        Assert.Equal(HttpStatusCode.Created, (await SayAsync(client, company.Token, orderId, "Здравствуйте! Когда сможете выйти?")).StatusCode);
        await Eventually.WaitAsync(
            async () => await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/notifications/telegram", offer.Blogger.Token)),
            s => !s.GetProperty("linked").GetBoolean(),
            "отвязка после блокировки бота");
    }

    [Fact]
    public async Task The_webhook_is_closed_when_telegram_is_off()
    {
        await using var api = messaging.CreateApi(settings =>
        {
            settings["Telegram:Mode"] = "Off";
            settings["Telegram:BotUsername"] = string.Empty;
        });
        var client = new AuthClient(api);
        var response = await client.Http.PostAsJsonAsync("/api/telegram/webhook", new { update_id = 1 });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var token = (await client.LoginAsync(await client.RegisterConfirmedAsync())).AccessToken;
        var status = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/notifications/telegram", token));
        Assert.False(status.GetProperty("available").GetBoolean());
        var link = await client.SendAsync(HttpMethod.Post, "/api/notifications/telegram/link", token);
        Assert.Equal("telegram.unavailable", (await AuthClient.ReadProblemAsync(link)).Code);
    }
}
