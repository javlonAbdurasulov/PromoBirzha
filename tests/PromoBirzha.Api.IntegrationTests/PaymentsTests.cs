using System.Net;
using static PromoBirzha.Api.IntegrationTests.MoneyTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Деньги: пополнение, эскроу заказа, выплаты. После каждого теста сумма всех счетов — ноль. Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class PaymentsTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Top_up_is_credited_once_even_if_confirmed_twice()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);

        var created = await client.SendAsync(HttpMethod.Post, "/api/wallet/top-ups", company.Token, new { amount = Amount(500_000) });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var topUp = await JsonAsync(created);
        Assert.Equal("pending", topUp.GetProperty("status").GetString());
        Assert.EndsWith($"/wallet/top-ups/{topUp.GetProperty("id").GetString()}", topUp.GetProperty("paymentUrl").GetString(), StringComparison.Ordinal);
        Assert.Equal("0", Available(await WalletAsync(client, company)));

        var url = $"/api/wallet/top-ups/{topUp.GetProperty("id").GetString()}/sandbox-complete";
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(HttpMethod.Post, url, company.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(HttpMethod.Post, url, company.Token)).StatusCode);

        Assert.Equal(Sums(500_000), Available(await WalletAsync(client, company)));
        var operations = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/wallet/operations", company.Token));
        var operation = Assert.Single(operations.GetProperty("items").EnumerateArray());
        Assert.Equal("topUp", operation.GetProperty("kind").GetString());
        Assert.Equal(Sums(500_000), operation.GetProperty("amount").GetProperty("amount").GetString());
        Assert.Equal(topUp.GetProperty("id").GetString(), operation.GetProperty("topUpId").GetString());

        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Top_up_amount_is_checked()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);

        foreach (var amount in new object[]
        {
            new { amount = "500", currency = "UZS" },
            new { amount = "1000050", currency = "UZS" },
            new { amount = Sums(500_000), currency = "USD" },
            new { amount = "abc", currency = "UZS" },
        })
        {
            var response = await client.SendAsync(HttpMethod.Post, "/api/wallet/top-ups", company.Token, new { amount });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.True((await AuthClient.ReadProblemAsync(response)).Errors!.ContainsKey("amount"));
        }

        // Блогер тоже пополняет баланс — чтобы заказывать рекламу у других (ADR 0023); чужое пополнение не видно никому.
        var blogger = await SignInAsync(client);
        Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(HttpMethod.Post, "/api/wallet/top-ups", blogger, new { amount = Amount(50_000) })).StatusCode);

        var mine = await JsonAsync(await client.SendAsync(HttpMethod.Post, "/api/wallet/top-ups", company.Token, new { amount = Amount(50_000) }));
        var other = await CompanyAsync(client);
        var id = mine.GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Post, $"/api/wallet/top-ups/{id}/sandbox-complete", other.Token)).StatusCode);
    }

    [Fact]
    public async Task Order_money_goes_company_escrow_blogger_minus_fixed_fee()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 2_000_000);
        var offer = await BloggerAsync(client, priceSums: 1_200_000);

        var created = await OrderAsync(client, company, offer);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = await JsonAsync(created);
        var orderId = order.GetProperty("id").GetString()!;
        Assert.Equal("awaitingBlogger", order.GetProperty("status").GetString());
        Assert.Equal(Sums(1_200_000), order.GetProperty("price").GetProperty("amount").GetString());
        Assert.Equal(Sums(1_188_000), order.GetProperty("bloggerPayout").GetProperty("amount").GetString());
        Assert.Equal("Кофейня, сезонное меню", order.GetProperty("topic").GetString());
        Assert.Equal("+998901234567", order.GetProperty("companyPhone").GetString());
        Assert.True(order.GetProperty("paymentDue").GetBoolean());
        Assert.Contains(api.Emails.To(offer.Blogger.Email), m => m.Subject.StartsWith("Новая заявка", StringComparison.Ordinal));

        // Заявка ничего не списывает: деньги замораживаются, когда блогер примет её (ADR 0022).
        var companyWallet = await WalletAsync(client, company);
        Assert.Equal(Sums(2_000_000), Available(companyWallet));
        Assert.Equal("0", InOrders(companyWallet));

        var accepted = await ActAsync(client, offer.Blogger, orderId, "accept");
        Assert.Equal("accepted", accepted.GetProperty("status").GetString());
        Assert.False(accepted.GetProperty("paymentDue").GetBoolean());
        companyWallet = await WalletAsync(client, company);
        Assert.Equal(Sums(800_000), Available(companyWallet));
        Assert.Equal(Sums(1_200_000), InOrders(companyWallet));
        Assert.Equal(Sums(1_188_000), InOrders(await WalletAsync(client, offer.Blogger)));

        // Место в дне занято: в профиле день по-прежнему рабочий, но для поста свободных мест нет (ADR 0023).
        var publicProfile = await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{offer.ProfileId}"));
        var booked = Assert.Single(publicProfile.GetProperty("booked").EnumerateArray());
        Assert.Equal(offer.FreeDay.ToString("yyyy-MM-dd"), booked.GetProperty("day").GetString());
        Assert.Equal(1, booked.GetProperty("taken").GetInt32());

        // До дня выхода ссылку не принимаем.
        var early = await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/publish", offer.Blogger.Token, new { url = "https://t.me/somechannel/12" });
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Equal("order.too_early", (await AuthClient.ReadProblemAsync(early)).Code);

        await ShiftAsync(api, orderId, publishOn: TashkentToday());
        var wrongUrl = await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/publish", offer.Blogger.Token, new { url = "https://instagram.com/p/xyz" });
        Assert.Equal(HttpStatusCode.BadRequest, wrongUrl.StatusCode);

        var published = await ActAsync(client, offer.Blogger, orderId, "publish", new { url = "https://t.me/somechannel/12" });
        Assert.Equal("published", published.GetProperty("status").GetString());
        Assert.True(published.TryGetProperty("autoCompleteAt", out var autoComplete) && autoComplete.GetString() is not null);

        var completed = await ActAsync(client, company, orderId, "confirm");
        Assert.Equal("completed", completed.GetProperty("status").GetString());

        var bloggerWallet = await WalletAsync(client, offer.Blogger);
        Assert.Equal(Sums(1_188_000), Available(bloggerWallet));
        Assert.Equal("0", InOrders(bloggerWallet));
        Assert.Equal("0", InOrders(await WalletAsync(client, company)));
        Assert.Contains(api.Emails.To(offer.Blogger.Email), m => m.Subject == "Оплата за пост пришла");

        // Второй раз деньги не уходят.
        await ActAsync(client, company, orderId, "confirm", expected: HttpStatusCode.Conflict);
        Assert.Equal(Sums(1_188_000), Available(await WalletAsync(client, offer.Blogger)));

        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Same_request_id_creates_one_request_and_a_request_needs_topic_and_phone()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, priceSums: 600_000);
        var requestId = Guid.NewGuid();

        var first = await JsonAsync(await OrderAsync(client, company, offer, requestId));
        var again = await JsonAsync(await OrderAsync(client, company, offer, requestId));
        Assert.Equal(first.GetProperty("id").GetString(), again.GetProperty("id").GetString());
        Assert.Equal(Sums(1_000_000), Available(await WalletAsync(client, company)));

        var noTopic = await client.SendAsync(HttpMethod.Post, "/api/orders", company.Token, new
        {
            requestId = Guid.NewGuid(),
            channelId = offer.ChannelId,
            format = "post",
            publishOn = offer.FreeDay.ToString("yyyy-MM-dd"),
            brief = "Расскажите о новом сезонном меню, ссылка на сайт в конце поста.",
        });
        Assert.True((await AuthClient.ReadProblemAsync(noTopic)).Errors!.ContainsKey("topic"));

        // Без телефона в профиле компании заявку не отправить: блогер должен видеть, с кем связаться.
        var silent = await CompanyAsync(client, topUpSums: 1_000_000);
        var saved = await client.SendAsync(HttpMethod.Put, "/api/company/profile", silent.Token, new
        {
            name = "Kofe Lab",
            industry = "Кофейни",
            website = (string?)null,
            city = "Ташкент",
            about = (string?)null,
            typicalBudget = (object?)null,
            phone = (string?)null,
        });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var noPhone = await OrderAsync(client, silent, offer);
        Assert.Equal("order.company_phone_required", (await AuthClient.ReadProblemAsync(noPhone)).Code);

        var badPhone = await client.SendAsync(HttpMethod.Put, "/api/company/profile", silent.Token, new
        {
            name = "Kofe Lab",
            industry = "Кофейни",
            website = (string?)null,
            city = "Ташкент",
            about = (string?)null,
            typicalBudget = (object?)null,
            phone = "+7 900 123 45 67",
        });
        Assert.True((await AuthClient.ReadProblemAsync(badPhone)).Errors!.ContainsKey("phone"));
    }

    [Fact]
    public async Task Not_enough_money_waits_for_payment_and_the_first_paid_request_takes_the_day()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var offer = await BloggerAsync(client, priceSums: 700_000);
        var poor = await CompanyAsync(client, topUpSums: 100_000);
        var second = await CompanyAsync(client, topUpSums: 100_000);
        var third = await CompanyAsync(client, topUpSums: 100_000);
        var fourth = await CompanyAsync(client, topUpSums: 100_000);
        var ids = new List<string>();
        foreach (var company in new[] { poor, second, third, fourth })
        {
            ids.Add(await PlaceOrderAsync(client, company, offer));
        }

        // Денег нет — блогер всё равно принимает, заявка ждёт оплаты; таких на день не больше трёх.
        for (var i = 0; i < 3; i++)
        {
            var waiting = await ActAsync(client, offer.Blogger, ids[i], "accept");
            Assert.Equal("awaitingPayment", waiting.GetProperty("status").GetString());
            Assert.True(waiting.TryGetProperty("payBy", out var payBy) && payBy.GetString() is not null);
        }

        var tooMany = await client.SendAsync(HttpMethod.Post, $"/api/orders/{ids[3]}/accept", offer.Blogger.Token);
        Assert.Equal("order.too_many_unpaid", (await AuthClient.ReadProblemAsync(tooMany)).Code);
        Assert.Equal(Sums(100_000), Available(await WalletAsync(client, poor)));
        Assert.Contains(api.Emails.To(poor.Email), m => m.Subject.Contains("оплатите", StringComparison.Ordinal));

        // Оплатить, пока денег нет, нельзя; пополнила — оплатила, день занят, остальные заявки закрыты.
        var broke = await client.SendAsync(HttpMethod.Post, $"/api/orders/{ids[1]}/pay", second.Token);
        Assert.Equal("payments.insufficient_funds", (await AuthClient.ReadProblemAsync(broke)).Code);
        await TopUpAsync(client, second, 600_000);
        var paid = await ActAsync(client, second, ids[1], "pay");
        Assert.Equal("accepted", paid.GetProperty("status").GetString());
        Assert.Equal("0", Available(await WalletAsync(client, second)));
        Assert.Equal(Sums(700_000), InOrders(await WalletAsync(client, second)));

        foreach (var (company, id) in new[] { (poor, ids[0]), (third, ids[2]), (fourth, ids[3]) })
        {
            var closed = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/orders/{id}", company.Token));
            Assert.Equal("declined", closed.GetProperty("status").GetString());
            Assert.Equal(Sums(100_000), Available(await WalletAsync(client, company)));
        }

        Assert.Contains(api.Emails.To(poor.Email), m => m.Subject.Contains("занят", StringComparison.Ordinal));
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Unpaid_request_closes_after_the_payment_deadline()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var offer = await BloggerAsync(client, priceSums: 300_000);
        var orderId = await PlaceOrderAsync(client, company, offer);
        await ActAsync(client, offer.Blogger, orderId, "accept");

        await ShiftAsync(api, orderId, payTimeOver: true);
        Assert.True(await SweepAsync(api) >= 1);
        var expired = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/orders/{orderId}", company.Token));
        Assert.Equal("expired", expired.GetProperty("status").GetString());
        Assert.Equal("0", Available(await WalletAsync(client, company)));
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Parallel_accepts_never_spend_more_than_the_balance()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offers = new[] { await BloggerAsync(client, 700_000), await BloggerAsync(client, 700_000), await BloggerAsync(client, 700_000) };
        var ids = new List<string>();
        foreach (var offer in offers)
        {
            ids.Add(await PlaceOrderAsync(client, company, offer));
        }

        var responses = await Task.WhenAll(offers.Select((offer, i) => client.SendAsync(HttpMethod.Post, $"/api/orders/{ids[i]}/accept", offer.Blogger.Token)));

        var statuses = new List<string>();
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            statuses.Add((await JsonAsync(response)).GetProperty("status").GetString()!);
        }

        Assert.Equal(1, statuses.Count(s => s == "accepted"));
        Assert.Equal(2, statuses.Count(s => s == "awaitingPayment"));
        Assert.Equal(Sums(300_000), Available(await WalletAsync(client, company)));
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Repeated_order_actions_after_a_lost_answer_move_money_once()
    {
        // Связь пропала после нажатия: ответ не дошёл, человек нажимает ещё раз — или два запроса уходят разом.
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, priceSums: 600_000);
        var orderId = await PlaceOrderAsync(client, company, offer);

        var accepts = await Task.WhenAll(
            client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/accept", offer.Blogger.Token),
            client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/accept", offer.Blogger.Token));
        Assert.Single(accepts, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(accepts.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        await ActAsync(client, offer.Blogger, orderId, "accept", expected: HttpStatusCode.Conflict);
        Assert.Equal(Sums(400_000), Available(await WalletAsync(client, company)));

        await ShiftAsync(api, orderId, publishOn: TashkentToday());
        await ActAsync(client, offer.Blogger, orderId, "publish", new { url = "https://t.me/somechannel/9" });
        await ActAsync(client, offer.Blogger, orderId, "publish", new { url = "https://t.me/somechannel/9" }, HttpStatusCode.Conflict);

        var confirms = await Task.WhenAll(
            client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/confirm", company.Token),
            client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/confirm", company.Token));
        Assert.Single(confirms, r => r.StatusCode == HttpStatusCode.OK);
        await ActAsync(client, company, orderId, "confirm", expected: HttpStatusCode.Conflict);

        // Блогер получил цену минус сбор ровно один раз, заказчик заплатил ровно один раз.
        Assert.Equal(Sums(588_000), Available(await WalletAsync(client, offer.Blogger)));
        Assert.Equal(Sums(400_000), Available(await WalletAsync(client, company)));
        Assert.Equal("0", InOrders(await WalletAsync(client, company)));
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Decline_cancel_and_silence_return_the_money()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 3_000_000);
        var offer = await BloggerAsync(client, priceSums: 500_000);

        var declinedId = await PlaceOrderAsync(client, company, offer);
        var tooShort = await client.SendAsync(HttpMethod.Post, $"/api/orders/{declinedId}/decline", offer.Blogger.Token, new { reason = "" });
        Assert.Equal(HttpStatusCode.BadRequest, tooShort.StatusCode);
        var declined = await ActAsync(client, offer.Blogger, declinedId, "decline", new { reason = "В этот день уже есть интеграция." });
        Assert.Equal("declined", declined.GetProperty("status").GetString());
        Assert.Equal("В этот день уже есть интеграция.", declined.GetProperty("closeReason").GetString());

        var cancelledId = await PlaceOrderAsync(client, company, offer);
        Assert.Equal("cancelled", (await ActAsync(client, company, cancelledId, "cancel", new { reason = (string?)null })).GetProperty("status").GetString());

        var silentId = await PlaceOrderAsync(client, company, offer);
        await ShiftAsync(api, silentId, respondTimeOver: true);
        await ActAsync(client, offer.Blogger, silentId, "accept", expected: HttpStatusCode.Conflict);
        Assert.True(await SweepAsync(api) >= 1);
        var silent = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/orders/{silentId}", company.Token));
        Assert.Equal("expired", silent.GetProperty("status").GetString());

        Assert.Equal(Sums(3_000_000), Available(await WalletAsync(client, company)));
        Assert.Equal("0", InOrders(await WalletAsync(client, company)));

        // Принятый заказ отменить нельзя, пока день выхода не прошёл.
        var acceptedId = await PlaceOrderAsync(client, company, offer);
        await ActAsync(client, offer.Blogger, acceptedId, "accept");
        var cancelAccepted = await client.SendAsync(HttpMethod.Post, $"/api/orders/{acceptedId}/cancel", company.Token, new { reason = (string?)null });
        Assert.Equal("order.cancel_after_accept", (await AuthClient.ReadProblemAsync(cancelAccepted)).Code);

        // День прошёл без поста — можно.
        await ShiftAsync(api, acceptedId, publishOn: TashkentToday().AddDays(-1));
        Assert.Equal("cancelled", (await ActAsync(client, company, acceptedId, "cancel", new { reason = "Пост не вышел." })).GetProperty("status").GetString());
        Assert.Equal(Sums(3_000_000), Available(await WalletAsync(client, company)));

        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Unconfirmed_post_is_paid_automatically_and_taken_day_cannot_be_accepted_twice()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 2_000_000);
        var offer = await BloggerAsync(client, priceSums: 400_000);

        var first = await PlaceOrderAsync(client, company, offer);
        var second = await PlaceOrderAsync(client, company, offer);
        await ActAsync(client, offer.Blogger, first, "accept");

        // Оплаченный заказ занял день — вторая заявка на него закрыта, принять её уже нельзя.
        var closed = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/orders/{second}", company.Token));
        Assert.Equal("declined", closed.GetProperty("status").GetString());
        var clash = await client.SendAsync(HttpMethod.Post, $"/api/orders/{second}/accept", offer.Blogger.Token);
        Assert.Equal("order.wrong_status", (await AuthClient.ReadProblemAsync(clash)).Code);

        await ShiftAsync(api, first, publishOn: TashkentToday());
        await ActAsync(client, offer.Blogger, first, "publish", new { url = "https://t.me/somechannel/7" });
        await ShiftAsync(api, first, confirmTimeOver: true);
        Assert.True(await SweepAsync(api) >= 1);

        var done = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/orders/{first}", offer.Blogger.Token));
        Assert.Equal("completed", done.GetProperty("status").GetString());
        Assert.Equal(Sums(388_000), Available(await WalletAsync(client, offer.Blogger)));
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Strangers_do_not_see_or_touch_an_order()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, priceSums: 100_000);
        var orderId = await PlaceOrderAsync(client, company, offer);

        var otherCompany = await CompanyAsync(client);
        var otherBlogger = await BloggerAsync(client, 100_000);

        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Get, $"/api/orders/{orderId}", otherCompany.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/cancel", otherCompany.Token, new { reason = (string?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/accept", otherBlogger.Blogger.Token)).StatusCode);

        // Исполнитель не подтверждает свой же заказ: блогер может быть заказчиком (ADR 0023), поэтому для чужой
        // стороны заказа ответ — «не найден», а не «нет прав». Компания не принимает — это только для блогеров.
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/confirm", offer.Blogger.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/accept", company.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.Http.GetAsync("/api/wallet")).StatusCode);
    }

    [Fact]
    public async Task Payouts_take_money_from_the_wallet_and_staff_pays_or_returns_it()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, priceSums: 1_000_000);
        var orderId = await PlaceOrderAsync(client, company, offer);
        await ActAsync(client, offer.Blogger, orderId, "accept");
        await ShiftAsync(api, orderId, publishOn: TashkentToday());
        await ActAsync(client, offer.Blogger, orderId, "publish", new { url = "https://t.me/somechannel/9" });
        await ActAsync(client, company, orderId, "confirm");
        Assert.Equal(Sums(988_000), Available(await WalletAsync(client, offer.Blogger)));

        var requisites = new { recipient = "Каримова Дилноза", bankName = "Kapitalbank", mfo = "01158", accountNumber = "2020 8000 9051 2345 4821" };

        var tooSmall = await client.SendAsync(HttpMethod.Post, "/api/wallet/payouts", offer.Blogger.Token, new { requestId = Guid.NewGuid(), amount = Amount(10_000), requisites });
        Assert.True((await AuthClient.ReadProblemAsync(tooSmall)).Errors!.ContainsKey("amount"));

        var badRequisites = await client.SendAsync(HttpMethod.Post, "/api/wallet/payouts", offer.Blogger.Token, new
        {
            requestId = Guid.NewGuid(),
            amount = Amount(100_000),
            requisites = new { recipient = "К", bankName = "", mfo = "123", accountNumber = "8600 1234 5678 9012" },
        });
        var errors = (await AuthClient.ReadProblemAsync(badRequisites)).Errors!;
        foreach (var field in new[] { "requisites.recipient", "requisites.bankName", "requisites.mfo", "requisites.accountNumber" })
        {
            Assert.True(errors.ContainsKey(field), $"Нет ошибки {field}");
        }

        var tooMuch = await client.SendAsync(HttpMethod.Post, "/api/wallet/payouts", offer.Blogger.Token, new { requestId = Guid.NewGuid(), amount = Amount(1_000_000), requisites });
        Assert.Equal("payments.insufficient_funds", (await AuthClient.ReadProblemAsync(tooMuch)).Code);

        var requestId = Guid.NewGuid();
        var paid = await JsonAsync(await client.SendAsync(HttpMethod.Post, "/api/wallet/payouts", offer.Blogger.Token, new { requestId, amount = Amount(600_000), requisites }));
        var repeat = await JsonAsync(await client.SendAsync(HttpMethod.Post, "/api/wallet/payouts", offer.Blogger.Token, new { requestId, amount = Amount(600_000), requisites }));
        Assert.Equal(paid.GetProperty("id").GetString(), repeat.GetProperty("id").GetString());
        Assert.Equal("Счёт •••• 4821, Kapitalbank", paid.GetProperty("requisites").GetString());

        var returned = await JsonAsync(await client.SendAsync(HttpMethod.Post, "/api/wallet/payouts", offer.Blogger.Token, new { requestId = Guid.NewGuid(), amount = Amount(388_000), requisites }));
        var wallet = await WalletAsync(client, offer.Blogger);
        Assert.Equal("0", Available(wallet));
        Assert.Equal(Sums(988_000), wallet.GetProperty("payoutsInProgress").GetProperty("amount").GetString());

        var admin = await AdminWithSecondFactorAsync(api, client);
        var queue = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/admin/payouts?status=requested", admin));
        var item = queue.EnumerateArray().Single(p => p.GetProperty("id").GetString() == paid.GetProperty("id").GetString());
        Assert.Equal("20208000905123454821", item.GetProperty("requisites").GetProperty("accountNumber").GetString());

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(HttpMethod.Get, "/api/admin/payouts", offer.Blogger.Token)).StatusCode);

        var markPaid = await client.SendAsync(HttpMethod.Post, $"/api/admin/payouts/{paid.GetProperty("id").GetString()}/paid", admin, new { bankReference = "ПП-1042" });
        Assert.Equal(HttpStatusCode.NoContent, markPaid.StatusCode);
        var twice = await client.SendAsync(HttpMethod.Post, $"/api/admin/payouts/{paid.GetProperty("id").GetString()}/reject", admin, new { reason = "Ошибка" });
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);

        var reject = await client.SendAsync(HttpMethod.Post, $"/api/admin/payouts/{returned.GetProperty("id").GetString()}/reject", admin, new { reason = "Счёт закрыт, укажите другой." });
        Assert.Equal(HttpStatusCode.NoContent, reject.StatusCode);

        wallet = await WalletAsync(client, offer.Blogger);
        Assert.Equal(Sums(388_000), Available(wallet));
        Assert.Equal("0", wallet.GetProperty("payoutsInProgress").GetProperty("amount").GetString());
        Assert.Contains(api.Emails.To(offer.Blogger.Email), m => m.Subject == "Выплата отправлена");
        Assert.Contains(api.Emails.To(offer.Blogger.Email), m => m.Subject == "Выплата не прошла");

        var mine = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/wallet/payouts", offer.Blogger.Token));
        Assert.DoesNotContain("20208000905123454821", mine.GetRawText(), StringComparison.Ordinal);
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Cash_part_bypasses_escrow_and_the_fee_comes_off_the_blogger_balance()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, priceSums: 1_000_000, cashSums: 400_000);

        var price = (await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{offer.ProfileId}")))
            .GetProperty("channels")[0].GetProperty("prices")[0];
        Assert.Equal(Sums(400_000), price.GetProperty("cash").GetProperty("amount").GetString());

        var order = await JsonAsync(await OrderAsync(client, company, offer));
        var orderId = order.GetProperty("id").GetString()!;
        Assert.Equal(Sums(1_000_000), order.GetProperty("price").GetProperty("amount").GetString());
        Assert.Equal(Sums(400_000), order.GetProperty("cashPart").GetProperty("amount").GetString());
        Assert.Equal(Sums(600_000), order.GetProperty("onlinePart").GetProperty("amount").GetString());
        Assert.Equal(Sums(FeeSums), order.GetProperty("platformFee").GetProperty("amount").GetString());
        Assert.Equal(Sums(600_000 - FeeSums), order.GetProperty("bloggerPayout").GetProperty("amount").GetString());

        // Замораживается только часть через сайт — когда блогер принял заявку.
        await ActAsync(client, offer.Blogger, orderId, "accept");
        Assert.Equal(Sums(400_000), Available(await WalletAsync(client, company)));
        Assert.Equal(Sums(600_000), InOrders(await WalletAsync(client, company)));
        Assert.Equal(Sums(600_000 - FeeSums), InOrders(await WalletAsync(client, offer.Blogger)));
        await ShiftAsync(api, orderId, publishOn: TashkentToday());
        await ActAsync(client, offer.Blogger, orderId, "publish", new { url = "https://t.me/somechannel/21" });
        await ActAsync(client, company, orderId, "confirm");

        var bloggerWallet = await WalletAsync(client, offer.Blogger);
        Assert.Equal(Sums(600_000 - FeeSums), Available(bloggerWallet));
        Assert.Equal(Sums(FeeSums), bloggerWallet.GetProperty("platformFee").GetProperty("amount").GetString());

        // В истории блогера — приход за пост и отдельной строкой сбор.
        var operations = (await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/wallet/operations", offer.Blogger.Token))).GetProperty("items");

        // У компании в истории — пополнение и оплата выполненного заказа.
        var companyOperations = (await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/wallet/operations", company.Token))).GetProperty("items");
        Assert.Equal(["orderPayment", "topUp"], companyOperations.EnumerateArray().Select(o => o.GetProperty("kind").GetString()!).ToArray());
        Assert.Contains(operations.EnumerateArray(), o => o.GetProperty("kind").GetString() == "orderIncome" && o.GetProperty("amount").GetProperty("amount").GetString() == Sums(600_000));
        Assert.Contains(operations.EnumerateArray(), o => o.GetProperty("kind").GetString() == "platformFee" && o.GetProperty("amount").GetProperty("amount").GetString() == Sums(-FeeSums));
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Refund_returns_only_the_online_part_and_takes_no_fee()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, priceSums: 1_000_000, cashSums: 700_000);

        var orderId = await PlaceOrderAsync(client, company, offer);
        await ActAsync(client, offer.Blogger, orderId, "accept");
        Assert.Equal(Sums(700_000), Available(await WalletAsync(client, company)));

        // Пост не вышел в день выхода — компания отменяет, возвращается часть через сайт.
        await ShiftAsync(api, orderId, publishOn: TashkentToday().AddDays(-1));
        await ActAsync(client, company, orderId, "cancel", new { reason = "Пост не вышел." });

        Assert.Equal(Sums(1_000_000), Available(await WalletAsync(client, company)));

        // Заморозка с возвратом — не настоящая оплата: в истории компании её нет, только пополнение.
        var history = (await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/wallet/operations", company.Token))).GetProperty("items");
        Assert.Equal("topUp", Assert.Single(history.EnumerateArray()).GetProperty("kind").GetString());
        Assert.Equal("0", Available(await WalletAsync(client, offer.Blogger)));
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Online_part_must_cover_the_fee()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var offer = await BloggerAsync(client, priceSums: 100_000);

        foreach (var cash in new[] { 100_000 - FeeSums + 1, 100_000 })
        {
            var saved = await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{offer.ChannelId}/prices", offer.Blogger.Token, new
            {
                prices = new[] { Price("post", Sums(100_000), cash: Sums(cash)) },
            });
            Assert.Equal(HttpStatusCode.BadRequest, saved.StatusCode);
            Assert.True((await AuthClient.ReadProblemAsync(saved)).Errors!.ContainsKey("prices[0].cash"));
        }

        var exact = await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{offer.ChannelId}/prices", offer.Blogger.Token, new
        {
            prices = new[] { Price("post", Sums(100_000), cash: Sums(100_000 - FeeSums)) },
        });
        Assert.Equal(HttpStatusCode.OK, exact.StatusCode);
    }

    [Fact]
    public async Task A_format_takes_as_many_ads_a_day_as_the_blogger_set()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var offer = await BloggerAsync(client, priceSums: 300_000);
        var setLimit = await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{offer.ChannelId}/prices", offer.Blogger.Token, new
        {
            prices = new[] { new { format = "post", price = Amount(300_000), pinHours = (int?)null, keepDays = (int?)null, note = (string?)null, dailyLimit = 2 } },
        });
        Assert.Equal(HttpStatusCode.OK, setLimit.StatusCode);
        var tooMany = await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{offer.ChannelId}/prices", offer.Blogger.Token, new
        {
            prices = new[] { new { format = "post", price = Amount(300_000), pinHours = (int?)null, keepDays = (int?)null, note = (string?)null, dailyLimit = 21 } },
        });
        Assert.Equal("price.daily_limit_invalid", (await AuthClient.ReadProblemAsync(tooMany)).Code);

        var first = await CompanyAsync(client, topUpSums: 1_000_000);
        var second = await CompanyAsync(client, topUpSums: 1_000_000);
        var third = await CompanyAsync(client, topUpSums: 1_000_000);
        var a = await PlaceOrderAsync(client, first, offer);
        var b = await PlaceOrderAsync(client, second, offer);
        var c = await PlaceOrderAsync(client, third, offer);

        // Первое место занято — третья заявка остаётся, второе занято — она закрывается, новых на этот день не принять.
        Assert.Equal("accepted", (await ActAsync(client, offer.Blogger, a, "accept")).GetProperty("status").GetString());
        Assert.Equal("awaitingBlogger", (await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/orders/{c}", third.Token))).GetProperty("status").GetString());
        Assert.Equal("accepted", (await ActAsync(client, offer.Blogger, b, "accept")).GetProperty("status").GetString());
        Assert.Equal("declined", (await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/orders/{c}", third.Token))).GetProperty("status").GetString());

        var full = await OrderAsync(client, third, offer);
        Assert.Equal("order.day_not_free", (await AuthClient.ReadProblemAsync(full)).Code);
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task A_free_today_can_be_ordered_and_the_blogger_answers_until_the_end_of_the_day()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var offer = await BloggerAsync(client, priceSums: 300_000);
        var today = TashkentToday();
        var calendar = await client.SendAsync(HttpMethod.Put, "/api/blogger/availability", offer.Blogger.Token, new
        {
            ranges = new[] { new { from = today.ToString("yyyy-MM-dd"), to = today.ToString("yyyy-MM-dd") } },
        });
        Assert.Equal(HttpStatusCode.OK, calendar.StatusCode);

        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var past = await OrderAsync(client, company, offer, day: today.AddDays(-1));
        Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);

        var placed = await OrderAsync(client, company, offer, day: today);
        Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
        var order = await JsonAsync(placed);
        Assert.True(order.GetProperty("respondBy").GetDateTimeOffset() > DateTimeOffset.UtcNow);

        var accepted = await ActAsync(client, offer.Blogger, order.GetProperty("id").GetString()!, "accept");
        Assert.Equal("accepted", accepted.GetProperty("status").GetString());
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task A_special_day_takes_fewer_ads_than_the_price_says()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var offer = await BloggerAsync(client, priceSums: 300_000);
        var setLimit = await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{offer.ChannelId}/prices", offer.Blogger.Token, new
        {
            prices = new[] { new { format = "post", price = Amount(300_000), pinHours = (int?)null, keepDays = (int?)null, note = (string?)null, dailyLimit = 2 } },
        });
        Assert.Equal(HttpStatusCode.OK, setLimit.StatusCode);

        // Обычно 2 поста в день, а в этот день — только 1.
        var special = await client.SendAsync(HttpMethod.Put, "/api/blogger/day-limits", offer.Blogger.Token, new
        {
            channelId = offer.ChannelId,
            format = "post",
            days = new[] { offer.FreeDay.ToString("yyyy-MM-dd") },
            dailyLimit = 1,
        });
        Assert.Equal(HttpStatusCode.OK, special.StatusCode);
        var dayLimit = (await JsonAsync(special)).GetProperty("channels")[0].GetProperty("prices")[0].GetProperty("dayLimits")[0];
        Assert.Equal(1, dayLimit.GetProperty("dailyLimit").GetInt32());

        var publicPrice = (await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{offer.ProfileId}"))).GetProperty("channels")[0].GetProperty("prices")[0];
        Assert.Equal(offer.FreeDay.ToString("yyyy-MM-dd"), publicPrice.GetProperty("dayLimits")[0].GetProperty("day").GetString());

        var noPrice = await client.SendAsync(HttpMethod.Put, "/api/blogger/day-limits", offer.Blogger.Token, new
        {
            channelId = offer.ChannelId,
            format = "story",
            days = new[] { offer.FreeDay.ToString("yyyy-MM-dd") },
            dailyLimit = 1,
        });
        Assert.Equal("day_limit.no_price", (await AuthClient.ReadProblemAsync(noPrice)).Code);

        var first = await CompanyAsync(client, topUpSums: 1_000_000);
        var second = await CompanyAsync(client, topUpSums: 1_000_000);
        var a = await PlaceOrderAsync(client, first, offer);
        var b = await PlaceOrderAsync(client, second, offer);

        // Единственное место занято — вторая заявка закрывается, хотя по прайсу мест два.
        Assert.Equal("accepted", (await ActAsync(client, offer.Blogger, a, "accept")).GetProperty("status").GetString());
        Assert.Equal("declined", (await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/orders/{b}", second.Token))).GetProperty("status").GetString());
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task A_blogger_orders_an_ad_of_their_channel_from_another_blogger()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var seller = await BloggerAsync(client, priceSums: 300_000);
        var buyer = await BloggerAsync(client, priceSums: 200_000, handle: "pb_buyer_" + Guid.NewGuid().ToString("N")[..8]);

        // Без телефона в анкете заявку не отправить; у себя заказать нельзя.
        var noPhone = await OrderAsync(client, buyer.Blogger, seller);
        Assert.Equal("order.company_phone_required", (await AuthClient.ReadProblemAsync(noPhone)).Code);
        var saved = await client.SendAsync(HttpMethod.Put, "/api/blogger/profile", buyer.Blogger.Token, new
        {
            displayName = "Азиз Техно",
            niche = "Техника",
            city = "Ташкент",
            about = (string?)null,
            phone = "90 765 43 21",
        });
        Assert.Equal("+998907654321", (await JsonAsync(saved)).GetProperty("phone").GetString());
        var own = await OrderAsync(client, buyer.Blogger, buyer);
        Assert.Equal("order.own_channel", (await AuthClient.ReadProblemAsync(own)).Code);

        await TopUpAsync(client, buyer.Blogger, 500_000);
        var order = await JsonAsync(await OrderAsync(client, buyer.Blogger, seller));
        var orderId = order.GetProperty("id").GetString()!;
        Assert.True(order.GetProperty("customerIsBlogger").GetBoolean());
        Assert.Equal("company", order.GetProperty("viewerSide").GetString());
        Assert.StartsWith("@pb_buyer_", order.GetProperty("companyName").GetString(), StringComparison.Ordinal);

        var seen = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/orders/{orderId}", seller.Blogger.Token));
        Assert.Equal("blogger", seen.GetProperty("viewerSide").GetString());
        Assert.Equal("+998907654321", seen.GetProperty("companyPhone").GetString());

        await ActAsync(client, seller.Blogger, orderId, "accept");
        var wallet = await WalletAsync(client, buyer.Blogger);
        Assert.Equal(Sums(200_000), Available(wallet));
        Assert.Equal(Sums(300_000), wallet.GetProperty("held").GetProperty("amount").GetString());
        await ShiftAsync(api, orderId, publishOn: TashkentToday());
        await ActAsync(client, seller.Blogger, orderId, "publish", new { url = "https://t.me/somechannel/31" });
        await ActAsync(client, buyer.Blogger, orderId, "confirm");
        Assert.Equal(Sums(300_000 - FeeSums), Available(await WalletAsync(client, seller.Blogger)));
        await AssertLedgerBalancedAsync(api);
    }
}
