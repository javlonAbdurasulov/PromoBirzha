using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Infrastructure.Persistence;
using static PromoBirzha.Api.IntegrationTests.MoneyTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>
/// Настоящие деньги (ADR 0016): сценарии песочницы Payme, Prepare/Complete Click, чеки, возврат и сверка.
/// Payme и Click «звонят» нам так же, как в жизни — HTTP-запросами на /api/payments/*. Нужен Docker.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class ProviderPaymentsTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Payme_sandbox_scenarios_credit_once_register_receipt_and_refund()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var topUp = await CreateTopUpAsync(client, company, 500_000, "payme");
        Assert.Equal("Payme", topUp.GetProperty("provider").GetString());
        Assert.StartsWith("https://test.paycom.uz/", topUp.GetProperty("paymentUrl").GetString(), StringComparison.Ordinal);
        var id = topUp.GetProperty("id").GetString()!;
        var account = new Dictionary<string, object> { ["top_up"] = id };
        var amount = 500_000L * 100;

        // Чужой ключ, неверная сумма, несуществующий счёт.
        Assert.Equal(-32504, ErrorCode(await PaymeAsync(api, "CheckPerformTransaction", new { amount, account }, key: "wrong")));
        Assert.Equal(-31001, ErrorCode(await PaymeAsync(api, "CheckPerformTransaction", new { amount = amount + 100, account })));
        var missing = await PaymeAsync(api, "CheckPerformTransaction", new { amount, account = new Dictionary<string, object> { ["top_up"] = Guid.NewGuid() } });
        Assert.Equal(-31050, ErrorCode(missing));
        Assert.Equal("top_up", missing.GetProperty("error").GetProperty("data").GetString());
        Assert.Equal(-32601, ErrorCode(await PaymeAsync(api, "DeleteEverything", new { })));

        var check = (await PaymeAsync(api, "CheckPerformTransaction", new { amount, account })).GetProperty("result");
        Assert.True(check.GetProperty("allow").GetBoolean());
        var item = check.GetProperty("detail").GetProperty("items")[0];
        Assert.Equal("10305008002000000", item.GetProperty("code").GetString());
        Assert.Equal(amount, item.GetProperty("price").GetInt64());

        // Создание идемпотентно; вторая транзакция на тот же счёт — «счёт занят».
        var transaction = "pm" + Guid.NewGuid().ToString("N")[..22];
        var time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var created = (await PaymeAsync(api, "CreateTransaction", new { id = transaction, time, amount, account })).GetProperty("result");
        Assert.Equal(1, created.GetProperty("state").GetInt32());
        var again = (await PaymeAsync(api, "CreateTransaction", new { id = transaction, time, amount, account })).GetProperty("result");
        Assert.Equal(created.GetProperty("transaction").GetString(), again.GetProperty("transaction").GetString());
        var busy = ErrorCode(await PaymeAsync(api, "CreateTransaction", new { id = "pm" + Guid.NewGuid().ToString("N")[..22], time, amount, account }));
        Assert.InRange(busy, -31099, -31050);

        // Проведение — один раз, повтор возвращает то же.
        Assert.Equal(2, (await PaymeAsync(api, "PerformTransaction", new { id = transaction })).GetProperty("result").GetProperty("state").GetInt32());
        Assert.Equal(2, (await PaymeAsync(api, "PerformTransaction", new { id = transaction })).GetProperty("result").GetProperty("state").GetInt32());
        Assert.Equal(Sums(500_000), Available(await WalletAsync(client, company)));
        Assert.Equal(-31003, ErrorCode(await PaymeAsync(api, "PerformTransaction", new { id = "nope" })));
        Assert.Equal(2, (await PaymeAsync(api, "CheckTransaction", new { id = transaction })).GetProperty("result").GetProperty("state").GetInt32());

        var statement = (await PaymeAsync(api, "GetStatement", new { from = time - 1000, to = time + 60_000 })).GetProperty("result").GetProperty("transactions");
        Assert.Contains(statement.EnumerateArray(), t => t.GetProperty("id").GetString() == transaction);

        // Чек: Payme присылает данные — ссылка появляется в пополнении.
        var qr = "https://ofd.soliq.uz/check?t=EP000000000001&r=1042";
        var fiscal = await PaymeAsync(api, "SetFiscalData", new
        {
            id = transaction,
            type = "PERFORM",
            fiscal_data = new { receipt_id = 1042, status_code = 0, message = "accepted", terminal_id = "EP000000000001", fiscal_sign = "123456789012", qr_code_url = qr, date = "20261206150000" },
        });
        Assert.True(fiscal.GetProperty("result").GetProperty("success").GetBoolean());
        Assert.Equal(-32001, ErrorCode(await PaymeAsync(api, "SetFiscalData", new { id = "nope", type = "PERFORM", fiscal_data = new { qr_code_url = qr } })));
        var withReceipt = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/wallet/top-ups/{id}", company.Token));
        Assert.Equal(qr, withReceipt.GetProperty("receiptUrl").GetString());

        // Отмена после оплаты: деньги списываются с баланса.
        var cancelled = (await PaymeAsync(api, "CancelTransaction", new { id = transaction, reason = 5 })).GetProperty("result");
        Assert.Equal(-2, cancelled.GetProperty("state").GetInt32());
        Assert.Equal("0", Available(await WalletAsync(client, company)));
        var refunded = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/wallet/top-ups/{id}", company.Token));
        Assert.Equal("refunded", refunded.GetProperty("status").GetString());
        var operations = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/wallet/operations", company.Token));
        Assert.Contains(operations.GetProperty("items").EnumerateArray(), o => o.GetProperty("kind").GetString() == "topUpRefund");
        var history = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/wallet/top-ups", company.Token));
        Assert.Equal(id, Assert.Single(history.EnumerateArray()).GetProperty("id").GetString());

        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Payme_cannot_cancel_spent_money_and_times_out_after_12_hours()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var topUp = await CreateTopUpAsync(client, company, 1_000_000, "payme");
        var id = topUp.GetProperty("id").GetString()!;
        var account = new Dictionary<string, object> { ["top_up"] = id };
        var amount = 1_000_000L * 100;
        var transaction = "pm" + Guid.NewGuid().ToString("N")[..22];
        await PaymeAsync(api, "CreateTransaction", new { id = transaction, time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), amount, account });
        await PaymeAsync(api, "PerformTransaction", new { id = transaction });

        // Песочница не «оплачивает» пополнение Payme.
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Post, $"/api/wallet/top-ups/{id}/sandbox-complete", company.Token)).StatusCode);

        // Деньги потрачены, когда блогер принял заявку и они ушли в эскроу (ADR 0022).
        var offer = await BloggerAsync(client, priceSums: 1_000_000);
        var orderId = await PlaceOrderAsync(client, company, offer);
        await ActAsync(client, offer.Blogger, orderId, "accept");
        Assert.Equal(-31007, ErrorCode(await PaymeAsync(api, "CancelTransaction", new { id = transaction, reason = 5 })));
        Assert.Equal(2, (await PaymeAsync(api, "CheckTransaction", new { id = transaction })).GetProperty("result").GetProperty("state").GetInt32());

        // 12 часов без оплаты — проводить нельзя, транзакция отменена с причиной 4.
        var late = await CreateTopUpAsync(client, company, 100_000, "payme");
        var lateAccount = new Dictionary<string, object> { ["top_up"] = late.GetProperty("id").GetString()! };
        var lateTransaction = "pm" + Guid.NewGuid().ToString("N")[..22];
        await PaymeAsync(api, "CreateTransaction", new { id = lateTransaction, time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), amount = 100_000L * 100, account = lateAccount });
        await BackdateAsync(api, lateTransaction, TimeSpan.FromHours(13));
        Assert.Equal(-31008, ErrorCode(await PaymeAsync(api, "PerformTransaction", new { id = lateTransaction })));
        var state = (await PaymeAsync(api, "CheckTransaction", new { id = lateTransaction })).GetProperty("result");
        Assert.Equal(-1, state.GetProperty("state").GetInt32());
        Assert.Equal(4, state.GetProperty("reason").GetInt32());

        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Click_prepare_and_complete_credit_once_and_receipt_is_registered()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var topUp = await CreateTopUpAsync(client, company, 200_000, "click");
        Assert.StartsWith("https://my.click.uz/services/pay?service_id=41000", topUp.GetProperty("paymentUrl").GetString(), StringComparison.Ordinal);
        var id = topUp.GetProperty("id").GetString()!;
        var clickTransId = Random.Shared.NextInt64(1_000_000, 9_000_000_000);
        var paydoc = Random.Shared.NextInt64(1_000_000, 9_000_000_000);

        Assert.Equal(-1, ClickError(await ClickAsync(api, prepare: true, clickTransId, paydoc, id, "200000.00", sign: "bad")));
        Assert.Equal(-2, ClickError(await ClickAsync(api, prepare: true, clickTransId, paydoc, id, "199999.00")));
        Assert.Equal(-5, ClickError(await ClickAsync(api, prepare: true, clickTransId, paydoc, Guid.NewGuid().ToString(), "200000.00")));
        Assert.Equal(-3, ClickError(await ClickAsync(api, prepare: true, clickTransId, paydoc, id, "200000.00", action: 1)));

        var prepared = await ClickAsync(api, prepare: true, clickTransId, paydoc, id, "200000.00");
        Assert.Equal(0, ClickError(prepared));
        var prepareId = prepared.GetProperty("merchant_prepare_id").GetInt64();
        Assert.Equal(prepareId, (await ClickAsync(api, prepare: true, clickTransId, paydoc, id, "200000")).GetProperty("merchant_prepare_id").GetInt64());

        Assert.Equal(-6, ClickError(await ClickAsync(api, prepare: false, clickTransId, paydoc, id, "200000.00", prepareId: prepareId + 1_000_000)));
        var completed = await ClickAsync(api, prepare: false, clickTransId, paydoc, id, "200000.00", prepareId: prepareId);
        Assert.Equal(0, ClickError(completed));
        Assert.Equal(prepareId, completed.GetProperty("merchant_confirm_id").GetInt64());
        Assert.Equal(-4, ClickError(await ClickAsync(api, prepare: false, clickTransId, paydoc, id, "200000.00", prepareId: prepareId)));
        Assert.Equal(Sums(200_000), Available(await WalletAsync(client, company)));

        // Очередь в тестах выключена: чек отправляет сверка — так же, как она добирает пропущенные.
        var admin = await AdminWithSecondFactorAsync(api, client);
        var report = await JsonAsync(await client.SendAsync(HttpMethod.Post, "/api/admin/payments/reconciliation", admin));
        Assert.DoesNotContain(report.GetProperty("issues").EnumerateArray(), i => i.GetString()!.Contains(id, StringComparison.Ordinal));

        var items = api.ClickApi.Submitted[paydoc];
        var position = Assert.Single(items);
        Assert.Equal(200_000L * 100, position.Price);
        Assert.Equal(2_142_857, position.Vat);
        Assert.Equal("309876543", position.CommissionInfo!.Tin);
        var registered = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/wallet/top-ups/{id}", company.Token));
        Assert.Equal(FakeClickMerchantApi.QrFor(paydoc), registered.GetProperty("receiptUrl").GetString());

        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Click_failed_debit_cancels_the_attempt_and_credits_nothing()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var id = (await CreateTopUpAsync(client, company, 100_000, "click")).GetProperty("id").GetString()!;
        var clickTransId = Random.Shared.NextInt64(1_000_000, 9_000_000_000);
        var prepareId = (await ClickAsync(api, prepare: true, clickTransId, 1, id, "100000.00")).GetProperty("merchant_prepare_id").GetInt64();

        Assert.Equal(-9, ClickError(await ClickAsync(api, prepare: false, clickTransId, 1, id, "100000.00", prepareId: prepareId, error: -5017)));
        Assert.Equal(-9, ClickError(await ClickAsync(api, prepare: false, clickTransId, 1, id, "100000.00", prepareId: prepareId)));
        Assert.Equal("0", Available(await WalletAsync(client, company)));
        var topUp = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/wallet/top-ups/{id}", company.Token));
        Assert.Equal("pending", topUp.GetProperty("status").GetString());

        // Новая попытка Click для того же пополнения проходит.
        var retry = Random.Shared.NextInt64(1_000_000, 9_000_000_000);
        var retryPrepare = (await ClickAsync(api, prepare: true, retry, 2, id, "100000.00")).GetProperty("merchant_prepare_id").GetInt64();
        Assert.Equal(0, ClickError(await ClickAsync(api, prepare: false, retry, 2, id, "100000.00", prepareId: retryPrepare)));
        Assert.Equal(Sums(100_000), Available(await WalletAsync(client, company)));
        await AssertLedgerBalancedAsync(api);
    }

    [Fact]
    public async Task Reconciliation_closes_stale_attempts_and_reports_mismatches_to_admins()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);

        // Попытка Click без Complete дольше часа — закрывается.
        var stale = (await CreateTopUpAsync(client, company, 100_000, "click")).GetProperty("id").GetString()!;
        var staleTrans = Random.Shared.NextInt64(1_000_000, 9_000_000_000);
        await ClickAsync(api, prepare: true, staleTrans, 3, stale, "100000.00");
        await BackdateAsync(api, staleTrans.ToString(CultureInfo.InvariantCulture), TimeSpan.FromHours(2));

        // Оплачено у Payme, а пополнение «потерялось» — расхождение.
        var broken = (await CreateTopUpAsync(client, company, 300_000, "payme")).GetProperty("id").GetString()!;
        var transaction = "pm" + Guid.NewGuid().ToString("N")[..22];
        var account = new Dictionary<string, object> { ["top_up"] = broken };
        await PaymeAsync(api, "CreateTransaction", new { id = transaction, time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), amount = 300_000L * 100, account });
        await PaymeAsync(api, "PerformTransaction", new { id = transaction });
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var brokenId = Guid.Parse(broken);
            await db.TopUps.Where(t => t.Id == brokenId).ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TopUpStatus.Pending));
        }

        var admin = await AdminWithSecondFactorAsync(api, client);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(HttpMethod.Post, "/api/admin/payments/reconciliation", company.Token)).StatusCode);
        var report = await JsonAsync(await client.SendAsync(HttpMethod.Post, "/api/admin/payments/reconciliation", admin));
        Assert.Equal("staff", report.GetProperty("trigger").GetString());
        Assert.True(report.GetProperty("cleanedUp").GetInt32() >= 1);
        Assert.Contains(report.GetProperty("issues").EnumerateArray(), i => i.GetString()!.Contains(broken, StringComparison.Ordinal));
        Assert.DoesNotContain(report.GetProperty("issues").EnumerateArray(), i => i.GetString()!.Contains(stale, StringComparison.Ordinal));

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var key = staleTrans.ToString(CultureInfo.InvariantCulture);
            var attempt = await db.ProviderPayments.AsNoTracking().SingleAsync(p => p.Provider == PaymentProvider.Click && p.ExternalId == key);
            Assert.Equal(ProviderPaymentState.Cancelled, attempt.State);
            Assert.Equal(CancelReasons.Timeout, attempt.CancelReason);
        }

        var reports = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/admin/payments/reconciliation", admin));
        Assert.Equal(report.GetProperty("id").GetString(), reports[0].GetProperty("id").GetString());
        var audit = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/admin/audit?action=payments.discrepancy&targetId={report.GetProperty("id").GetString()}", admin));
        Assert.Single(audit.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Company_saves_legal_name_and_tin_for_closing_documents()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);

        var bad = await client.SendAsync(HttpMethod.Put, "/api/company/requisites", company.Token, new { legalName = "ООО «Kofe Lab»", tin = "30987654" });
        Assert.True((await AuthClient.ReadProblemAsync(bad)).Errors!.ContainsKey("tin"));

        var saved = await client.SendAsync(HttpMethod.Put, "/api/company/requisites", company.Token, new { legalName = "ООО «Kofe Lab»", tin = "309 876 543" });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var profile = await JsonAsync(saved);
        Assert.Equal("309876543", profile.GetProperty("tin").GetString());
        Assert.Equal("ООО «Kofe Lab»", profile.GetProperty("legalName").GetString());

        var blogger = await SignInAsync(client);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(HttpMethod.Put, "/api/company/requisites", blogger, new { legalName = "x", tin = "309876543" })).StatusCode);
    }

    [Fact]
    public async Task Wallet_lists_methods_and_rejects_unknown_method()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);

        var methods = (await WalletAsync(client, company)).GetProperty("methods").EnumerateArray().Select(m => m.GetString()).ToList();
        Assert.Equal(new string?[] { "sandbox", "payme", "click" }, methods);
        var unknown = await client.SendAsync(HttpMethod.Post, "/api/wallet/top-ups", company.Token, new { amount = Amount(50_000), method = "uzum" });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
    }

    private static async Task<JsonElement> CreateTopUpAsync(AuthClient client, Party company, long sums, string method)
    {
        var created = await client.SendAsync(HttpMethod.Post, "/api/wallet/top-ups", company.Token, new { amount = Amount(sums), method });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return await JsonAsync(created);
    }

    private static async Task<JsonElement> PaymeAsync(ApiFactory api, string method, object parameters, string key = TestPayme.Key)
    {
        using var http = api.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/payme")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { id = Random.Shared.Next(1, int.MaxValue), method, @params = parameters }),
                Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"Paycom:{key}")));
        using var response = await http.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static int ErrorCode(JsonElement reply) => reply.GetProperty("error").GetProperty("code").GetInt32();

    private static async Task<JsonElement> ClickAsync(
        ApiFactory api,
        bool prepare,
        long clickTransId,
        long paydoc,
        string merchantTransId,
        string amount,
        long? prepareId = null,
        int? action = null,
        int error = 0,
        string? sign = null)
    {
        var fields = new Dictionary<string, string>
        {
            ["click_trans_id"] = clickTransId.ToString(CultureInfo.InvariantCulture),
            ["service_id"] = "41000",
            ["click_paydoc_id"] = paydoc.ToString(CultureInfo.InvariantCulture),
            ["merchant_trans_id"] = merchantTransId,
            ["amount"] = amount,
            ["action"] = (action ?? (prepare ? 0 : 1)).ToString(CultureInfo.InvariantCulture),
            ["error"] = error.ToString(CultureInfo.InvariantCulture),
            ["error_note"] = error == 0 ? "Success" : "Insufficient funds",
            ["sign_time"] = "2026-12-06 15:00:00",
        };
        if (!prepare)
        {
            fields["merchant_prepare_id"] = (prepareId ?? 0).ToString(CultureInfo.InvariantCulture);
        }

        var source = fields["click_trans_id"] + fields["service_id"] + TestClick.SecretKey + fields["merchant_trans_id"]
            + (prepare ? string.Empty : fields["merchant_prepare_id"]) + fields["amount"] + fields["action"] + fields["sign_time"];
        fields["sign_string"] = sign ?? Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(source)));

        using var http = api.CreateClient();
        using var response = await http.PostAsync(prepare ? "/api/payments/click/prepare" : "/api/payments/click/complete", new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static int ClickError(JsonElement reply) => reply.GetProperty("error").GetInt32();

    /// <summary>Сдвинуть создание попытки в прошлое — часы двигать нельзя (протухнут токены входа).</summary>
    private static async Task BackdateAsync(ApiFactory api, string externalId, TimeSpan age)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var when = DateTimeOffset.UtcNow - age;
        var updated = await db.ProviderPayments.Where(p => p.ExternalId == externalId).ExecuteUpdateAsync(s => s.SetProperty(p => p.CreatedAt, when));
        Assert.Equal(1, updated);
    }
}
