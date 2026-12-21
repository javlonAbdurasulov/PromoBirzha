using System.Net;
using System.Text.Json;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Профиль блогера: анкета, площадки, прайс, календарь, проверка владения. Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class BloggerProfileTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Blogger_fills_profile_channel_prices_and_calendar()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var token = await BloggerWithProfileAsync(client);

        var channel = await AddChannelAsync(client, token, "telegram", "https://t.me/Tashkent_Food");
        Assert.Equal("tashkent_food", channel.GetProperty("handle").GetString());
        Assert.Equal("https://t.me/tashkent_food", channel.GetProperty("url").GetString());
        Assert.Equal("declared", channel.GetProperty("stats").GetProperty("statsLevel").GetString());
        Assert.Equal("unverified", channel.GetProperty("ownership").GetProperty("status").GetString());
        Assert.StartsWith("PB-", channel.GetProperty("ownership").GetProperty("code").GetString(), StringComparison.Ordinal);
        var channelId = channel.GetProperty("id").GetString();

        var prices = await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{channelId}/prices", token, new
        {
            prices = new[] { Price("post", "120000000") },
        });
        Assert.Equal(HttpStatusCode.OK, prices.StatusCode);

        var calendar = await client.SendAsync(HttpMethod.Put, "/api/blogger/availability", token, new
        {
            ranges = new[]
            {
                new { from = SafeFutureDay.ToString("yyyy-MM-dd"), to = SafeFutureDay.AddDays(1).ToString("yyyy-MM-dd") },
                new { from = SafeFutureDay.AddDays(2).ToString("yyyy-MM-dd"), to = SafeFutureDay.AddDays(4).ToString("yyyy-MM-dd") },
            },
        });
        Assert.Equal(HttpStatusCode.OK, calendar.StatusCode);
        var profile = await JsonAsync(calendar);

        // Соседние периоды склеились в один.
        var availability = profile.GetProperty("availability");
        Assert.Equal(1, availability.GetArrayLength());
        Assert.Equal(SafeFutureDay.AddDays(4).ToString("yyyy-MM-dd"), availability[0].GetProperty("to").GetString());

        var price = profile.GetProperty("channels")[0].GetProperty("prices")[0];
        Assert.Equal("post", price.GetProperty("format").GetString());
        Assert.Equal("120000000", price.GetProperty("price").GetProperty("amount").GetString());
        Assert.Equal("UZS", price.GetProperty("price").GetProperty("currency").GetString());

        // Для заказчика профиль виден без кода проверки и помечен как неподтверждённый.
        var publicProfile = await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{profile.GetProperty("id").GetString()}"));
        Assert.False(publicProfile.GetProperty("hasVerifiedChannel").GetBoolean());
        var publicChannel = publicProfile.GetProperty("channels")[0];
        Assert.False(publicChannel.GetProperty("ownershipVerified").GetBoolean());
        Assert.Equal(channelId, publicChannel.GetProperty("id").GetString());
        Assert.False(publicChannel.TryGetProperty("ownership", out _));
        Assert.Equal(1, publicChannel.GetProperty("prices").GetArrayLength());
    }

    [Fact]
    public async Task Blogger_confirms_numbers_are_still_actual_and_only_the_date_moves()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var alice = await BloggerWithProfileAsync(client, "Алиса");
        var added = await AddChannelAsync(client, alice, "instagram", "@alice.food");
        var channelId = added.GetProperty("id").GetString();
        var before = added.GetProperty("stats").GetProperty("statsUpdatedAt").GetDateTime();

        var response = await client.SendAsync(HttpMethod.Post, $"/api/blogger/channels/{channelId}/stats-actual", alice);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stats = (await JsonAsync(response)).GetProperty("stats");
        Assert.True(stats.GetProperty("statsUpdatedAt").GetDateTime() >= before);
        Assert.Equal(added.GetProperty("stats").GetProperty("subscribers").GetRawText(), stats.GetProperty("subscribers").GetRawText());
        Assert.Equal("declared", stats.GetProperty("statsLevel").GetString());
    }

    [Fact]
    public async Task Blogger_cannot_change_another_bloggers_channel_prices_or_dates()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var alice = await BloggerWithProfileAsync(client, "Алиса");
        var bob = await BloggerWithProfileAsync(client, "Боб");
        var aliceChannel = (await AddChannelAsync(client, alice, "instagram", "@alice.food")).GetProperty("id").GetString();

        var attempts = new[]
        {
            await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{aliceChannel}", bob, new { platform = "instagram", handle = "bob", subscribers = 1 }),
            await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{aliceChannel}/prices", bob, new { prices = new[] { Price("post", "100") } }),
            await client.SendAsync(HttpMethod.Post, $"/api/blogger/channels/{aliceChannel}/ownership-check", bob),
            await client.SendAsync(HttpMethod.Post, $"/api/blogger/channels/{aliceChannel}/stats-actual", bob),
            await client.SendAsync(HttpMethod.Delete, $"/api/blogger/channels/{aliceChannel}", bob),
        };

        Assert.All(attempts, response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));

        var own = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/blogger/profile", alice));
        var channel = Assert.Single(own.GetProperty("channels").EnumerateArray());
        Assert.Equal("alice.food", channel.GetProperty("handle").GetString());
        Assert.Equal(0, channel.GetProperty("prices").GetArrayLength());
        Assert.Equal("unverified", channel.GetProperty("ownership").GetProperty("status").GetString());

        // Календарь у каждого свой: запрос Боба не трогает даты Алисы.
        await client.SendAsync(HttpMethod.Put, "/api/blogger/availability", alice, new
        {
            ranges = new[] { new { from = SafeFutureDay.ToString("yyyy-MM-dd"), to = SafeFutureDay.ToString("yyyy-MM-dd") } },
        });
        await client.SendAsync(HttpMethod.Put, "/api/blogger/availability", bob, new { ranges = Array.Empty<object>() });
        var after = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/blogger/profile", alice));
        Assert.Equal(1, after.GetProperty("availability").GetArrayLength());
    }

    [Fact]
    public async Task Roles_are_enforced_on_profile_endpoints()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var blogger = await SignInAsync(client, "blogger");
        var company = await SignInAsync(client, "company");

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(HttpMethod.Get, "/api/blogger/profile", company)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(HttpMethod.Get, "/api/company/profile", blogger)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(HttpMethod.Get, "/api/moderation/ownership", blogger)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.Http.GetAsync("/api/blogger/profile")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Get, "/api/blogger/profile", blogger)).StatusCode);
    }

    [Fact]
    public async Task Free_days_are_set_per_channel_and_orders_follow_them()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var offer = await MoneyTestKit.BloggerAsync(client, 1_000_000);
        var instagram = await AddChannelAsync(client, offer.Blogger.Token, "instagram", "free.days" + Guid.NewGuid().ToString("N")[..6]);
        var instagramId = instagram.GetProperty("id").GetString()!;

        // Новая площадка без дат: «Telegram свободен» не значит «Instagram свободен».
        var own = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/blogger/profile", offer.Blogger.Token));
        var channels = own.GetProperty("channels").EnumerateArray().ToDictionary(c => c.GetProperty("id").GetString()!);
        Assert.Equal(1, channels[offer.ChannelId].GetProperty("availability").GetArrayLength());
        Assert.Equal(0, channels[instagramId].GetProperty("availability").GetArrayLength());

        // Даты одной площадки не трогают другую.
        var day = SafeFutureDay.AddDays(10);
        var saved = await client.SendAsync(HttpMethod.Put, "/api/blogger/availability", offer.Blogger.Token, new
        {
            ranges = new[] { new { from = day.ToString("yyyy-MM-dd"), to = day.AddDays(2).ToString("yyyy-MM-dd") } },
            channelIds = new[] { instagramId },
        });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var after = (await JsonAsync(saved)).GetProperty("channels").EnumerateArray().ToDictionary(c => c.GetProperty("id").GetString()!);
        Assert.Equal(day.ToString("yyyy-MM-dd"), after[instagramId].GetProperty("availability")[0].GetProperty("from").GetString());
        Assert.Equal(offer.FreeDay.AddDays(-1).ToString("yyyy-MM-dd"), after[offer.ChannelId].GetProperty("availability")[0].GetProperty("from").GetString());

        // Заказчик видит даты каждой площадки; заказ в Telegram на день, свободный только в Instagram, не пройдёт.
        var publicProfile = await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{offer.ProfileId}"));
        Assert.All(publicProfile.GetProperty("channels").EnumerateArray(), c => Assert.Equal(1, c.GetProperty("availability").GetArrayLength()));
        var company = await MoneyTestKit.CompanyAsync(client, topUpSums: 2_000_000);
        var busy = await MoneyTestKit.OrderAsync(client, company, offer, day: day);
        Assert.Equal(HttpStatusCode.Conflict, busy.StatusCode);
        Assert.Equal("order.day_not_free", (await AuthClient.ReadProblemAsync(busy)).Code);

        var unknown = await client.SendAsync(HttpMethod.Put, "/api/blogger/availability", offer.Blogger.Token, new
        {
            ranges = Array.Empty<object>(),
            channelIds = new[] { Guid.NewGuid() },
        });
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Calendar_rejects_overlapping_and_past_ranges()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var token = await BloggerWithProfileAsync(client);

        var overlap = await client.SendAsync(HttpMethod.Put, "/api/blogger/availability", token, new
        {
            ranges = new[]
            {
                new { from = SafeFutureDay.ToString("yyyy-MM-dd"), to = SafeFutureDay.AddDays(5).ToString("yyyy-MM-dd") },
                new { from = SafeFutureDay.AddDays(5).ToString("yyyy-MM-dd"), to = SafeFutureDay.AddDays(7).ToString("yyyy-MM-dd") },
            },
        });
        Assert.Equal(HttpStatusCode.BadRequest, overlap.StatusCode);
        Assert.Equal("availability.overlap", (await AuthClient.ReadProblemAsync(overlap)).Code);

        var past = await client.SendAsync(HttpMethod.Put, "/api/blogger/availability", token, new
        {
            ranges = new[] { new { from = "2020-01-01", to = "2020-01-02" } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);
        Assert.Equal("availability.in_past", (await AuthClient.ReadProblemAsync(past)).Code);
    }

    [Theory]
    [InlineData("tiktok", "story", "100000", "UZS", "price.format_not_supported")]
    [InlineData("telegram", "post", "100000", "USD", "money.unsupported_currency")]
    [InlineData("telegram", "post", "0", "UZS", "price.not_positive")]
    [InlineData("telegram", "post", "12.5", "UZS", "validation.failed")]
    public async Task Invalid_prices_are_rejected(string platform, string format, string amount, string currency, string code)
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var token = await BloggerWithProfileAsync(client);
        var handle = platform == "telegram" ? "tashkent_food" : "foodie.uz";
        var channelId = (await AddChannelAsync(client, token, platform, handle)).GetProperty("id").GetString();

        var response = await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{channelId}/prices", token, new
        {
            prices = new[] { Price(format, amount, currency) },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await AuthClient.ReadProblemAsync(response);
        if (code == "money.unsupported_currency")
        {
            Assert.Equal("validation.failed", problem.Code);
            Assert.NotNull(problem.Errors);
            Assert.Contains("prices[0].price", problem.Errors.Keys);
        }
        else
        {
            Assert.Equal(code, problem.Code);
        }
    }

    [Fact]
    public async Task Formats_on_a_blocked_platform_are_not_sold()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var token = await BloggerWithProfileAsync(client);
        var channel = await AddChannelAsync(client, token, "instagram", "foodie.uz");
        var channelId = channel.GetProperty("id").GetString();
        var profileId = (await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/blogger/profile", token))).GetProperty("id").GetString();
        await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{channelId}/prices", token, new { prices = new[] { Price("post", "50000000") } });

        // Тот же блогер на рынке, где Instagram запрещён.
        await using var blockedApi = postgres.CreateApi(settings => settings["Market:BlockedPlatforms:0"] = "Instagram");
        var blockedClient = new AuthClient(blockedApi);

        var market = await JsonAsync(await blockedClient.Http.GetAsync("/api/market"));
        var instagram = market.GetProperty("platforms").EnumerateArray().Single(p => p.GetProperty("code").GetString() == "instagram");
        Assert.False(instagram.GetProperty("adsAllowed").GetBoolean());

        var publicProfile = await JsonAsync(await blockedClient.Http.GetAsync($"/api/bloggers/{profileId}"));
        Assert.Equal(0, publicProfile.GetProperty("channels")[0].GetProperty("prices").GetArrayLength());

        var relogin = await new AuthClient(blockedApi).LoginAsync(
            (await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/me", token))).GetProperty("email").GetString()!);
        var sell = await blockedClient.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{channelId}/prices", relogin.AccessToken, new
        {
            prices = new[] { Price("story", "10000000") },
        });
        Assert.Equal(HttpStatusCode.BadRequest, sell.StatusCode);
        Assert.Equal("price.platform_blocked", (await AuthClient.ReadProblemAsync(sell)).Code);
    }

    [Fact]
    public async Task Moderator_confirms_ownership_and_the_same_account_cannot_be_verified_twice()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var owner = await BloggerWithProfileAsync(client, "Настоящий владелец");
        var impostor = await BloggerWithProfileAsync(client, "Самозванец");
        var admin = await AdminWithSecondFactorAsync(api, client);
        var handle = $"food_{Guid.NewGuid():N}"[..20];

        var ownerChannel = (await AddChannelAsync(client, owner, "telegram", handle)).GetProperty("id").GetString();
        var impostorChannel = (await AddChannelAsync(client, impostor, "telegram", handle)).GetProperty("id").GetString();

        var pending = await JsonAsync(await client.SendAsync(HttpMethod.Post, $"/api/blogger/channels/{ownerChannel}/ownership-check", owner));
        Assert.Equal("pending", pending.GetProperty("ownership").GetProperty("status").GetString());
        await client.SendAsync(HttpMethod.Post, $"/api/blogger/channels/{impostorChannel}/ownership-check", impostor);

        var queue = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/moderation/ownership", admin));
        Assert.Contains(queue.EnumerateArray(), item => item.GetProperty("channelId").GetString() == ownerChannel);

        var approve = await client.SendAsync(HttpMethod.Post, $"/api/moderation/ownership/{ownerChannel}/approve", admin);
        Assert.Equal(HttpStatusCode.NoContent, approve.StatusCode);

        var second = await client.SendAsync(HttpMethod.Post, $"/api/moderation/ownership/{impostorChannel}/approve", admin);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("channel.ownership_taken", (await AuthClient.ReadProblemAsync(second)).Code);

        var reject = await client.SendAsync(HttpMethod.Post, $"/api/moderation/ownership/{impostorChannel}/reject", admin, new
        {
            reason = "Кода нет в описании канала.",
        });
        Assert.Equal(HttpStatusCode.NoContent, reject.StatusCode);

        var ownerProfile = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/blogger/profile", owner));
        Assert.True(ownerProfile.GetProperty("hasVerifiedChannel").GetBoolean());
        var impostorProfile = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/blogger/profile", impostor));
        var ownership = impostorProfile.GetProperty("channels")[0].GetProperty("ownership");
        Assert.Equal("rejected", ownership.GetProperty("status").GetString());
        Assert.Equal("Кода нет в описании канала.", ownership.GetProperty("rejectReason").GetString());
    }

    [Fact]
    public async Task Topics_are_chosen_from_the_list_and_kept_when_not_sent()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var token = await BloggerWithProfileAsync(client);

        object Body(object? topics) => new { displayName = "Дилноза Каримова", niche = "Обзоры кафе Ташкента", topics };
        static string?[] Topics(JsonElement profile) => profile.GetProperty("topics").EnumerateArray().Select(t => t.GetString()).ToArray();

        // Повтор отбрасывается, порядок выбора сохраняется.
        var saved = await client.SendAsync(HttpMethod.Put, "/api/blogger/profile", token, Body(new[] { "food", "travel", "food" }));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var profile = await JsonAsync(saved);
        Assert.Equal(new[] { "food", "travel" }, Topics(profile));

        // Старый клиент без поля topics тематики не стирает.
        var withoutField = await client.SendAsync(HttpMethod.Put, "/api/blogger/profile", token, new { displayName = "Дилноза", niche = "Еда" });
        Assert.Equal(new[] { "food", "travel" }, Topics(await JsonAsync(withoutField)));

        var publicProfile = await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{profile.GetProperty("id").GetString()}"));
        Assert.Equal(new[] { "food", "travel" }, Topics(publicProfile));

        foreach (var invalid in new object[] { Array.Empty<string>(), new[] { "food", "travel", "tech", "auto" } })
        {
            var rejected = await client.SendAsync(HttpMethod.Put, "/api/blogger/profile", token, Body(invalid));
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.True((await AuthClient.ReadProblemAsync(rejected)).Errors!.ContainsKey("topics"));
        }

        var unknown = await client.SendAsync(HttpMethod.Put, "/api/blogger/profile", token, Body(new[] { "cooking" }));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
    }

    [Fact]
    public async Task Stale_version_gets_409_instead_of_overwriting()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var token = await BloggerWithProfileAsync(client);
        var version = (await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/blogger/profile", token))).GetProperty("version").GetUInt32();

        object Body(string name) => new { displayName = name, niche = "Еда", version };

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(HttpMethod.Put, "/api/blogger/profile", token, Body("Первая вкладка"))).StatusCode);
        var stale = await client.SendAsync(HttpMethod.Put, "/api/blogger/profile", token, Body("Вторая вкладка"));

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("profile.version_conflict", (await AuthClient.ReadProblemAsync(stale)).Code);
        var current = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/blogger/profile", token));
        Assert.Equal("Первая вкладка", current.GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task Verification_fields_in_the_request_are_ignored()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var token = await BloggerWithProfileAsync(client);

        var response = await client.SendAsync(HttpMethod.Post, "/api/blogger/channels", token, new
        {
            platform = "youtube",
            handle = "@FoodTashkent",
            subscribers = 9_000_000,
            averageViews = 5_000_000,
            statsPeriodDays = 30,
            statsPostsCount = 10,
            statsLevel = "verified",
            ownershipStatus = "verified",
            ownership = new { status = "verified" },
            hasVerifiedChannel = true,
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var channel = await JsonAsync(response);
        Assert.Equal("declared", channel.GetProperty("stats").GetProperty("statsLevel").GetString());
        Assert.Equal("unverified", channel.GetProperty("ownership").GetProperty("status").GetString());
    }

    [Fact]
    public async Task Views_without_period_are_rejected()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var token = await BloggerWithProfileAsync(client);

        var response = await client.SendAsync(HttpMethod.Post, "/api/blogger/channels", token, new
        {
            platform = "telegram",
            handle = "tashkent_food",
            subscribers = 48_000,
            averageViews = 12_000,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await AuthClient.ReadProblemAsync(response);
        Assert.NotNull(problem.Errors);
        Assert.Contains("statsPeriodDays", problem.Errors.Keys);
    }

    [Fact]
    public async Task Blogger_chooses_the_main_account_and_loses_it_with_the_channel()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var token = await BloggerWithProfileAsync(client);
        var first = await AddChannelAsync(client, token, "telegram", "main" + Guid.NewGuid().ToString("N")[..8]);
        var second = await AddChannelAsync(client, token, "instagram", "insta" + Guid.NewGuid().ToString("N")[..8]);
        var secondId = second.GetProperty("id").GetString();

        // Не выбирал — основным считается старейший (оба без проверки и без разницы в аудитории не хуже).
        var before = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/blogger/profile", token));
        Assert.NotEqual(JsonValueKind.Null, before.GetProperty("primaryChannelId").ValueKind);
        Assert.False(before.GetProperty("primaryChannelChosen").GetBoolean());

        var chosen = await client.SendAsync(HttpMethod.Put, "/api/blogger/profile/primary-channel", token, new { channelId = secondId });
        Assert.Equal(HttpStatusCode.OK, chosen.StatusCode);
        var profile = await JsonAsync(chosen);
        Assert.Equal(secondId, profile.GetProperty("primaryChannelId").GetString());
        Assert.True(profile.GetProperty("primaryChannelChosen").GetBoolean());

        var publicView = await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{profile.GetProperty("id").GetString()}"));
        Assert.Equal(secondId, publicView.GetProperty("primaryChannelId").GetString());

        var stranger = await client.SendAsync(HttpMethod.Put, "/api/blogger/profile/primary-channel", token, new { channelId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.NotFound, stranger.StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(HttpMethod.Delete, $"/api/blogger/channels/{secondId}", token)).StatusCode);
        var after = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/blogger/profile", token));
        Assert.Equal(first.GetProperty("id").GetString(), after.GetProperty("primaryChannelId").GetString());
        Assert.False(after.GetProperty("primaryChannelChosen").GetBoolean());
    }
}
