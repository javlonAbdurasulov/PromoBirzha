using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PromoBirzha.Domain.Users;
using PromoBirzha.Infrastructure.Persistence;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Профиль компании, смена почты, согласие на рассылки. Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class CompanyAndAccountTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Company_saves_profile_with_budget_in_sums()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var token = await SignInAsync(client, "company");

        var response = await client.SendAsync(HttpMethod.Put, "/api/company/profile", token, new
        {
            name = "Плов Центр",
            industry = "Рестораны",
            website = "plov.uz",
            city = "Ташкент",
            typicalBudget = new { amount = "300000000", currency = "UZS" },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = await JsonAsync(response);
        Assert.Equal("https://plov.uz/", profile.GetProperty("website").GetString());
        Assert.Equal("300000000", profile.GetProperty("typicalBudget").GetProperty("amount").GetString());
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://plov.uz")]
    [InlineData("localhost")]
    public async Task Company_website_must_be_a_web_address(string website)
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var token = await SignInAsync(client, "company");

        var response = await client.SendAsync(HttpMethod.Put, "/api/company/profile", token, new
        {
            name = "Плов Центр",
            industry = "Рестораны",
            website,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await AuthClient.ReadProblemAsync(response);
        Assert.NotNull(problem.Errors);
        Assert.Contains("website", problem.Errors.Keys);
    }

    [Fact]
    public async Task Email_changes_only_after_the_link_sent_to_the_new_address()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var oldEmail = await client.RegisterConfirmedAsync();
        var session = await client.LoginAsync(oldEmail);
        var newEmail = AuthClient.NewEmail();

        var wrongPassword = await client.SendAsync(HttpMethod.Post, "/api/auth/change-email", session.AccessToken, new
        {
            password = "not-my-password",
            newEmail,
        });
        Assert.Equal(HttpStatusCode.BadRequest, wrongPassword.StatusCode);

        var request = await client.SendAsync(HttpMethod.Post, "/api/auth/change-email", session.AccessToken, new
        {
            password = AuthClient.Password,
            newEmail,
        });
        Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        Assert.Contains(api.Emails.To(oldEmail), m => m.Subject.Contains("смену почты", StringComparison.Ordinal));

        // Пока ссылку не открыли, почта прежняя.
        await client.LoginAsync(oldEmail);

        var confirm = await client.Http.PostAsJsonAsync("/api/auth/confirm-email-change", new
        {
            token = client.LastToken(newEmail, "confirm-email-change"),
        });
        Assert.Equal(HttpStatusCode.NoContent, confirm.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(HttpMethod.Get, "/api/me", session.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostLoginAsync(oldEmail)).StatusCode);
        var relogin = await client.LoginAsync(newEmail);
        Assert.Equal(newEmail, relogin.User.Email);
    }

    [Fact]
    public async Task Taken_email_is_not_revealed_on_change_request()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var taken = await client.RegisterConfirmedAsync();
        var session = await client.LoginAsync(await client.RegisterConfirmedAsync());

        var response = await client.SendAsync(HttpMethod.Post, "/api/auth/change-email", session.AccessToken, new
        {
            password = AuthClient.Password,
            newEmail = taken,
        });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Contains(api.Emails.To(taken), m => m.Subject.Contains("привязать", StringComparison.Ordinal));
        Assert.DoesNotContain(api.Emails.To(taken), m => m.Body.Contains("#token=", StringComparison.Ordinal) && m.Subject.Contains("новую почту", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Marketing_consent_is_optional_and_stored_separately()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var withConsent = AuthClient.NewEmail();
        var withoutConsent = AuthClient.NewEmail();

        foreach (var (email, accept) in new[] { (withConsent, true), (withoutConsent, false) })
        {
            var response = await client.Http.PostAsJsonAsync("/api/auth/register", new
            {
                email,
                password = AuthClient.Password,
                accountType = "blogger",
                acceptedTermsVersion = AuthClient.LegalVersion,
                acceptedPrivacyVersion = AuthClient.LegalVersion,
                acceptMarketing = accept,
            });
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        }

        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        async Task<bool> HasMarketing(string email)
        {
            var userId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
            return await db.UserConsents.AnyAsync(c => c.UserId == userId && c.Document == LegalDocument.Marketing);
        }

        Assert.True(await HasMarketing(withConsent));
        Assert.False(await HasMarketing(withoutConsent));
    }
}
