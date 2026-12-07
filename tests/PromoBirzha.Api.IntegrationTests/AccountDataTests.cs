using System.Net;
using System.Text.Json;
using static PromoBirzha.Api.IntegrationTests.MoneyTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Свои данные: выгрузка, удаление аккаунта, согласие с новой редакцией документов. Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class AccountDataTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Export_is_a_json_file_with_own_data_and_without_secrets()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 100_000);

        var response = await client.SendAsync(HttpMethod.Get, "/api/me/export", company.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("promobirzha-data-", response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"'), StringComparison.Ordinal);

        var text = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(text);
        var root = json.RootElement;
        Assert.Equal(company.Email, root.GetProperty("account").GetProperty("email").GetString());
        Assert.Equal(2, root.GetProperty("consents").GetArrayLength());
        Assert.Equal("Kofe Lab", root.GetProperty("companyProfile").GetProperty("name").GetString());
        Assert.Equal(1, root.GetProperty("wallet").GetProperty("topUps").GetArrayLength());
        Assert.NotEqual(0, root.GetProperty("sessions").GetArrayLength());
        Assert.DoesNotContain("passwordHash", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("twoFactorSecret", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Deleted_account_cannot_log_in_and_its_email_can_register_again()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var offer = await BloggerAsync(client, priceSums: 300_000);
        var session = await client.LoginAsync(offer.Blogger.Email);

        var wrong = await client.SendAsync(HttpMethod.Post, "/api/me/delete", offer.Blogger.Token, new { password = "wrong-password-123" });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);

        var deleted = await client.SendAsync(HttpMethod.Post, "/api/me/delete", offer.Blogger.Token, new { password = AuthClient.Password });
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostLoginAsync(offer.Blogger.Email)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.RefreshAsync(session.RefreshToken)).StatusCode);

        // Профиль пропал: публичная страница — 404, на почту прощальное письмо.
        var profile = await client.Http.GetAsync($"/api/bloggers/{offer.ProfileId}");
        Assert.Equal(HttpStatusCode.NotFound, profile.StatusCode);
        Assert.Contains(api.Emails.To(offer.Blogger.Email), m => m.Subject.Contains("удалён", StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.Accepted, (await client.RegisterAsync(offer.Blogger.Email)).StatusCode);
    }

    [Fact]
    public async Task Account_with_money_or_an_open_order_cannot_be_deleted()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 500_000);
        var offer = await BloggerAsync(client, priceSums: 300_000);
        await PlaceOrderAsync(client, company, offer);

        var companyDelete = await client.SendAsync(HttpMethod.Post, "/api/me/delete", company.Token, new { password = AuthClient.Password });
        Assert.Equal(HttpStatusCode.Conflict, companyDelete.StatusCode);
        Assert.Equal("account.open_orders", (await AuthClient.ReadProblemAsync(companyDelete)).Code);

        var bloggerDelete = await client.SendAsync(HttpMethod.Post, "/api/me/delete", offer.Blogger.Token, new { password = AuthClient.Password });
        Assert.Equal("account.open_orders", (await AuthClient.ReadProblemAsync(bloggerDelete)).Code);

        var rich = await CompanyAsync(client, topUpSums: 100_000);
        var richDelete = await client.SendAsync(HttpMethod.Post, "/api/me/delete", rich.Token, new { password = AuthClient.Password });
        Assert.Equal("account.balance_not_empty", (await AuthClient.ReadProblemAsync(richDelete)).Code);
    }

    [Fact]
    public async Task New_terms_edition_asks_for_consent_until_it_is_accepted()
    {
        string email;
        await using (var before = postgres.CreateApi())
        {
            email = await new AuthClient(before).RegisterConfirmedAsync();
        }

        await using var api = postgres.CreateApi(settings => settings["Legal:TermsVersion"] = "2027-02-01");
        var client = new AuthClient(api);
        var token = (await client.LoginAsync(email)).AccessToken;

        var status = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/me/legal", token));
        Assert.True(status.GetProperty("updateRequired").GetBoolean());
        Assert.Equal(AuthClient.LegalVersion, status.GetProperty("acceptedTermsVersion").GetString());

        var stale = await client.SendAsync(HttpMethod.Post, "/api/me/legal", token, new { termsVersion = AuthClient.LegalVersion, privacyVersion = AuthClient.LegalVersion });
        Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);

        var accepted = await client.SendAsync(HttpMethod.Post, "/api/me/legal", token, new { termsVersion = "2027-02-01", privacyVersion = AuthClient.LegalVersion });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var after = await JsonAsync(accepted);
        Assert.False(after.GetProperty("updateRequired").GetBoolean());
        Assert.Equal("2027-02-01", after.GetProperty("acceptedTermsVersion").GetString());
    }
}
