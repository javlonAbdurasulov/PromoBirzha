using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PromoBirzha.Application.Orders;
using PromoBirzha.Domain.Files;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Persistence;
using static PromoBirzha.Api.IntegrationTests.MoneyTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Отчёт по рекламе: просмотры через 24 часа и 7 дней (ADR 0038). Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class AdReportTests(PostgresFixture postgres)
{
    private static async Task<(Party Company, Party Blogger, string OrderId)> PublishedAsync(ApiFactory api, AuthClient client)
    {
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, 1_000_000);
        var orderId = await PlaceOrderAsync(client, company, offer);
        await ActAsync(client, offer.Blogger, orderId, "accept");
        await ShiftAsync(api, orderId, publishOn: TashkentToday());
        await ActAsync(client, offer.Blogger, orderId, "publish", new { url = "https://t.me/somechannel/42" });
        return (company, offer.Blogger, orderId);
    }

    /// <summary>Будто ссылку прислали столько времени назад.</summary>
    private static Task AgoAsync(ApiFactory api, string orderId, TimeSpan ago) => InDbAsync(api, db =>
    {
        var id = Guid.Parse(orderId);
        var moment = DateTimeOffset.UtcNow - ago;
        return db.Orders.Where(o => o.Id == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.PublishedAt, (DateTimeOffset?)moment));
    });

    private static async Task<T> InDbAsync<T>(ApiFactory api, Func<AppDbContext, Task<T>> action)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static async Task RemindAsync(ApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IAdReportService>().RemindAsync(CancellationToken.None);
    }

    private static Task<HttpResponseMessage> SubmitAsync(AuthClient client, Party who, string orderId, string period, int views, params Guid[] files) =>
        client.SendAsync(HttpMethod.Put, $"/api/orders/{orderId}/report/{period}", who.Token, new { views, fileIds = files });

    private static async Task<JsonElement[]> PeriodsAsync(AuthClient client, Party who, string orderId) =>
        (await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/orders/{orderId}/report", who.Token))).GetProperty("periods").EnumerateArray().ToArray();

    private static async Task<string> CodeAsync(HttpResponseMessage response) => (await AuthClient.ReadProblemAsync(response)).Code;

    [Fact]
    public async Task Each_number_is_accepted_only_in_its_own_time_and_money_does_not_depend_on_it()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var (company, blogger, orderId) = await PublishedAsync(api, client);

        Assert.Equal(["upcoming", "upcoming"], (await PeriodsAsync(client, company, orderId)).Select(p => p.GetProperty("state").GetString()!));
        Assert.Equal("report.too_early", await CodeAsync(await SubmitAsync(client, blogger, orderId, "day", 5000)));

        // Заказ выполнен без отчёта: оплата от него не зависит. Отчёт после этого всё равно можно прислать.
        await ActAsync(client, company, orderId, "confirm");
        await AgoAsync(api, orderId, TimeSpan.FromHours(25));
        Assert.True((await PeriodsAsync(client, blogger, orderId))[0].GetProperty("canSubmit").GetBoolean());
        Assert.False((await PeriodsAsync(client, company, orderId))[0].GetProperty("canSubmit").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(client, blogger, orderId, "day", 5000)).StatusCode);

        // Опечатку можно исправить, заказчик это видит.
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(client, blogger, orderId, "day", 5200)).StatusCode);
        var day = (await PeriodsAsync(client, company, orderId))[0];
        Assert.Equal(5200, day.GetProperty("views").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, day.GetProperty("correctedAt").ValueKind);

        // Счётчик не убывает.
        await AgoAsync(api, orderId, TimeSpan.FromDays(8));
        Assert.Equal(HttpStatusCode.BadRequest, (await SubmitAsync(client, blogger, orderId, "week", 5100)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(client, blogger, orderId, "week", 9000)).StatusCode);

        await InDbAsync(api, db =>
        {
            var id = Guid.Parse(orderId);
            var old = DateTimeOffset.UtcNow.AddHours(-25);
            return db.AdReports.Where(r => r.OrderId == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.SubmittedAt, (DateTimeOffset?)old));
        });
        Assert.Equal("report.correction_over", await CodeAsync(await SubmitAsync(client, blogger, orderId, "week", 9500)));
    }

    [Fact]
    public async Task Late_day_number_is_refused_because_the_counter_already_shows_more()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var (company, blogger, orderId) = await PublishedAsync(api, client);
        await AgoAsync(api, orderId, TimeSpan.FromDays(4));

        Assert.Equal("missed", (await PeriodsAsync(client, company, orderId))[0].GetProperty("state").GetString());
        Assert.Equal("report.too_late", await CodeAsync(await SubmitAsync(client, blogger, orderId, "day", 5000)));

        // У сторис недельной цифры нет.
        await InDbAsync(api, db =>
        {
            var id = Guid.Parse(orderId);
            return db.Orders.Where(o => o.Id == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.Format, AdFormat.Story));
        });
        Assert.Single(await PeriodsAsync(client, company, orderId));
        Assert.Equal(HttpStatusCode.NotFound, (await SubmitAsync(client, blogger, orderId, "week", 5000)).StatusCode);
    }

    [Fact]
    public async Task Only_the_blogger_submits_and_strangers_see_neither_report_nor_screenshot()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var (company, blogger, orderId) = await PublishedAsync(api, client);
        var stranger = await CompanyAsync(client);
        await AgoAsync(api, orderId, TimeSpan.FromHours(30));

        var fileId = await InDbAsync(api, async db =>
        {
            var id = Guid.Parse(orderId);
            var owner = await db.Orders.Where(o => o.Id == id).Select(o => o.BloggerUserId).SingleAsync();
            var file = StoredFile.Create(owner, FilePurpose.ReportProof, "views.png", "image/png", 1000, DateTimeOffset.UtcNow).Value;
            file.MarkUploaded(DateTimeOffset.UtcNow);
            file.MarkReady(1000, new string('a', 64), DateTimeOffset.UtcNow);
            db.StoredFiles.Add(file);
            await db.SaveChangesAsync();
            return file.Id;
        });

        Assert.Equal(HttpStatusCode.NotFound, (await SubmitAsync(client, company, orderId, "day", 5000)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(client, blogger, orderId, "day", 5000, fileId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Get, $"/api/orders/{orderId}/report", stranger.Token)).StatusCode);
        var shot = Assert.Single((await PeriodsAsync(client, company, orderId))[0].GetProperty("screenshots").EnumerateArray().ToArray());
        Assert.Equal(fileId.ToString(), shot.GetProperty("id").GetString());

        async Task<bool> SeesAsync(Party who)
        {
            await using var scope = api.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userId = await db.Users.Where(u => u.Email == who.Email).Select(u => u.Id).SingleAsync();
            var files = scope.ServiceProvider.GetRequiredService<PromoBirzha.Application.Files.IFileService>();
            return (await files.DownloadAsync(userId, isStaff: false, fileId, asAttachment: false, CancellationToken.None)).IsSuccess;
        }

        Assert.True(await SeesAsync(company));
        Assert.False(await SeesAsync(stranger));

        // Исправление без файла убирает скриншот.
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(client, blogger, orderId, "day", 5000)).StatusCode);
        Assert.Empty((await PeriodsAsync(client, company, orderId))[0].GetProperty("screenshots").EnumerateArray());
        Assert.False(await SeesAsync(company));
    }

    [Fact]
    public async Task Blogger_is_reminded_once_per_number_and_not_about_old_orders()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var (_, blogger, orderId) = await PublishedAsync(api, client);
        var id = Guid.Parse(orderId);
        Task<int> RemindedAsync() => InDbAsync(api, db => db.AdReports.CountAsync(r => r.OrderId == id && r.RemindedAt != null));

        await RemindAsync(api);
        Assert.Equal(0, await RemindedAsync());

        await AgoAsync(api, orderId, TimeSpan.FromHours(25));
        await RemindAsync(api);
        await RemindAsync(api);
        Assert.Equal(1, await RemindedAsync());
        var payloads = await InDbAsync(api, db => db.OutboxMessages.AsNoTracking().Where(m => m.Type == "notification.v1").Select(m => m.Payload).ToListAsync());
        Assert.Single(payloads, p => p.Contains(orderId, StringComparison.Ordinal)
            && JsonDocument.Parse(p).RootElement.EnumerateObject().Any(f => f.Value.ToString() == "Сколько просмотров через 24 часа?"));

        // Напоминание не мешает прислать цифру.
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(client, blogger, orderId, "day", 5000)).StatusCode);

        await AgoAsync(api, orderId, TimeSpan.FromDays(12));
        await RemindAsync(api);
        Assert.Equal(1, await RemindedAsync());
    }
}
