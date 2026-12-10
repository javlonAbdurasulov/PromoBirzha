using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PromoBirzha.Application.Orders;
using PromoBirzha.Application.Payments;
using PromoBirzha.Infrastructure.Persistence;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>
/// Шаги для тестов денег. Сроки (день выхода, время на ответ) сдвигаем в базе, а не часами:
/// часы двигать нельзя — вместе с ними протухнут токены входа.
/// </summary>
internal static class MoneyTestKit
{
    public sealed record Party(string Email, string Token);

    public sealed record BloggerOffer(Party Blogger, string ProfileId, string ChannelId, DateOnly FreeDay);

    /// <summary>«1 200 000» сумов → «120000000» минимальных единиц.</summary>
    public static string Sums(long sums) => (sums * 100).ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static object Amount(long sums) => new { amount = Sums(sums), currency = "UZS" };

    public static async Task<Party> CompanyAsync(AuthClient client, long topUpSums = 0)
    {
        var email = await client.RegisterConfirmedAsync(accountType: "company");
        var token = (await client.LoginAsync(email)).AccessToken;
        var profile = await client.SendAsync(HttpMethod.Put, "/api/company/profile", token, new
        {
            name = "Kofe Lab",
            industry = "Кофейни",
            website = (string?)null,
            city = "Ташкент",
            about = (string?)null,
            typicalBudget = (object?)null,
            phone = "+998 90 123 45 67",
        });
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);

        var company = new Party(email, token);
        if (topUpSums > 0)
        {
            await TopUpAsync(client, company, topUpSums);
        }

        return company;
    }

    public static async Task TopUpAsync(AuthClient client, Party company, long sums)
    {
        var created = await client.SendAsync(HttpMethod.Post, "/api/wallet/top-ups", company.Token, new { amount = Amount(sums) });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await JsonAsync(created)).GetProperty("id").GetString();
        var paid = await client.SendAsync(HttpMethod.Post, $"/api/wallet/top-ups/{id}/sandbox-complete", company.Token);
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
    }

    /// <summary>Сбор платформы по умолчанию (appsettings: Payments:PlatformFeeSums).</summary>
    public const long FeeSums = 12_000;

    /// <summary>Блогер с Telegram-каналом, ценой поста (<paramref name="cashSums"/> из неё — наличными) и свободным днём через три дня.</summary>
    public static async Task<BloggerOffer> BloggerAsync(AuthClient client, long priceSums, string? handle = null, long? cashSums = null)
    {
        var email = await client.RegisterConfirmedAsync();
        var token = (await client.LoginAsync(email)).AccessToken;
        var saved = await client.SendAsync(HttpMethod.Put, "/api/blogger/profile", token, new
        {
            displayName = "Дилноза Каримова",
            niche = "Еда и рестораны",
            city = "Ташкент",
            about = (string?)null,
        });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var profileId = (await JsonAsync(saved)).GetProperty("id").GetString()!;

        var channel = await AddChannelAsync(client, token, "telegram", handle ?? "pb" + Guid.NewGuid().ToString("N")[..12]);
        var channelId = channel.GetProperty("id").GetString()!;
        var prices = await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{channelId}/prices", token, new
        {
            prices = new[] { Price("post", Sums(priceSums), cash: cashSums is { } cash ? Sums(cash) : null) },
        });
        Assert.Equal(HttpStatusCode.OK, prices.StatusCode);

        var day = SafeFutureDay;
        var calendar = await client.SendAsync(HttpMethod.Put, "/api/blogger/availability", token, new
        {
            ranges = new[] { new { from = day.AddDays(-1).ToString("yyyy-MM-dd"), to = day.AddDays(1).ToString("yyyy-MM-dd") } },
        });
        Assert.Equal(HttpStatusCode.OK, calendar.StatusCode);

        return new BloggerOffer(new Party(email, token), profileId, channelId, day);
    }

    public static Task<HttpResponseMessage> OrderAsync(AuthClient client, Party company, BloggerOffer offer, Guid? requestId = null, DateOnly? day = null) =>
        client.SendAsync(HttpMethod.Post, "/api/orders", company.Token, new
        {
            requestId = requestId ?? Guid.NewGuid(),
            channelId = offer.ChannelId,
            format = "post",
            publishOn = (day ?? offer.FreeDay).ToString("yyyy-MM-dd"),
            brief = "Расскажите о новом сезонном меню, ссылка на сайт в конце поста.",
            topic = "Кофейня, сезонное меню",
        });

    public static async Task<string> PlaceOrderAsync(AuthClient client, Party company, BloggerOffer offer)
    {
        var response = await OrderAsync(client, company, offer);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("id").GetString()!;
    }

    public static async Task<JsonElement> WalletAsync(AuthClient client, Party party) =>
        await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/wallet", party.Token));

    public static string Available(JsonElement wallet) => wallet.GetProperty("available").GetProperty("amount").GetString()!;

    public static string InOrders(JsonElement wallet) => wallet.GetProperty("inOrders").GetProperty("amount").GetString()!;

    public static async Task<JsonElement> ActAsync(AuthClient client, Party party, string orderId, string action, object? body = null, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/{action}", party.Token, body);
        Assert.Equal(expected, response.StatusCode);
        return await JsonAsync(response);
    }

    /// <summary>Сдвинуть сроки заказа в базе: будто наступил день выхода или прошло время на ответ.</summary>
    public static async Task ShiftAsync(ApiFactory api, string orderId, DateOnly? publishOn = null, bool respondTimeOver = false, bool confirmTimeOver = false, bool payTimeOver = false)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var id = Guid.Parse(orderId);
        var past = DateTimeOffset.UtcNow.AddMinutes(-1);

        if (publishOn is { } day)
        {
            await db.Orders.Where(o => o.Id == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.PublishOn, day));
        }

        if (respondTimeOver)
        {
            await db.Orders.Where(o => o.Id == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.RespondBy, past));
        }

        if (payTimeOver)
        {
            await db.Orders.Where(o => o.Id == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.PayBy, (DateTimeOffset?)past));
        }

        if (confirmTimeOver)
        {
            await db.Orders.Where(o => o.Id == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.AutoCompleteAt, (DateTimeOffset?)past));
        }
    }

    public static async Task<int> SweepAsync(ApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IOrderService>().SweepAsync(CancellationToken.None);
    }

    /// <summary>Главный инвариант: деньги не появляются и не исчезают.</summary>
    public static async Task AssertLedgerBalancedAsync(ApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var check = await scope.ServiceProvider.GetRequiredService<IPayoutAdminService>().CheckLedgerAsync(CancellationToken.None);
        Assert.True(check.Balanced, $"Сумма счетов {check.AccountsSum}, расхождений с проводками: {check.MismatchedAccounts}.");
    }

    public static DateOnly TashkentToday() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Tashkent")).DateTime);
}
