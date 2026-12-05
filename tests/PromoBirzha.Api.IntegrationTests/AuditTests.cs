using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PromoBirzha.Infrastructure.Persistence;
using static PromoBirzha.Api.IntegrationTests.MoneyTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Журнал действий сотрудников: пишется вместе с действием, читает только админ, изменить нельзя. Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class AuditTests(PostgresFixture postgres)
{
    private static async Task<JsonElement> AuditAsync(AuthClient client, string token, string query = "") =>
        await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/admin/audit" + query, token));

    [Fact]
    public async Task Dispute_decisions_and_payouts_are_recorded_and_only_admins_read_them()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var admin = await AdminWithSecondFactorAsync(api, client);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, 1_000_000);
        var orderId = await PlaceOrderAsync(client, company, offer);
        await ActAsync(client, offer.Blogger, orderId, "accept");
        await ShiftAsync(api, orderId, publishOn: TashkentToday());
        await ActAsync(client, offer.Blogger, orderId, "publish", new { url = "https://t.me/somechannel/77" });
        await ActAsync(client, company, orderId, "dispute", new { reason = "Пост удалили через час после выхода, а договаривались на неделю." });

        var resolve = await client.SendAsync(HttpMethod.Post, $"/api/admin/disputes/{orderId}/resolve", admin, new
        {
            decision = "blogger",
            comment = "Пост провисел неделю, скриншоты блогера это подтверждают.",
        });
        Assert.Equal(HttpStatusCode.OK, resolve.StatusCode);

        var requisites = new { recipient = "Каримова Дилноза", bankName = "Kapitalbank", mfo = "01158", accountNumber = "2020 8000 9051 2345 4821" };
        var payout = await JsonAsync(await client.SendAsync(HttpMethod.Post, "/api/wallet/payouts", offer.Blogger.Token, new { requestId = Guid.NewGuid(), amount = Amount(600_000), requisites }));
        var payoutId = payout.GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(HttpMethod.Post, $"/api/admin/payouts/{payoutId}/paid", admin, new { bankReference = "ПП-2077" })).StatusCode);

        var disputes = await AuditAsync(client, admin, $"?action=dispute.resolved&targetId={orderId}");
        var dispute = Assert.Single(disputes.GetProperty("items").EnumerateArray());
        Assert.Equal("admin", dispute.GetProperty("actorRole").GetString());
        Assert.NotNull(dispute.GetProperty("actorEmail").GetString());
        Assert.StartsWith("Оплата блогеру", dispute.GetProperty("details").GetString(), StringComparison.Ordinal);

        var paid = Assert.Single((await AuditAsync(client, admin, $"?action=payout.paid&targetId={payoutId}")).GetProperty("items").EnumerateArray());
        var details = paid.GetProperty("details").GetString()!;
        Assert.Contains("ПП-2077", details, StringComparison.Ordinal);
        Assert.DoesNotContain("2020 8000 9051 2345 4821", details, StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(HttpMethod.Get, "/api/admin/audit", company.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.Http.GetAsync("/api/admin/audit")).StatusCode);
    }

    [Fact]
    public async Task The_journal_cannot_be_rewritten_even_from_the_database()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var admin = await AdminWithSecondFactorAsync(api, client);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, 1_000_000);
        var orderId = await PlaceOrderAsync(client, company, offer);
        await ActAsync(client, offer.Blogger, orderId, "accept");
        await ShiftAsync(api, orderId, publishOn: TashkentToday());
        await ActAsync(client, offer.Blogger, orderId, "publish", new { url = "https://t.me/somechannel/78" });
        await ActAsync(client, company, orderId, "dispute", new { reason = "Пост удалили через час после выхода, а договаривались на неделю." });
        await client.SendAsync(HttpMethod.Post, $"/api/admin/disputes/{orderId}/resolve", admin, new
        {
            decision = "company",
            comment = "Пост удалён раньше срока, деньги возвращены компании.",
        });

        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var target = Guid.Parse(orderId);
        Assert.True(await db.AuditEntries.AnyAsync(e => e.TargetId == target));

        await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlAsync($"UPDATE audit_log SET \"Details\" = 'переписано' WHERE \"TargetId\" = {target}"));
        await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlAsync($"DELETE FROM audit_log WHERE \"TargetId\" = {target}"));
        Assert.True(await db.AuditEntries.AnyAsync(e => e.TargetId == target));
    }
}
