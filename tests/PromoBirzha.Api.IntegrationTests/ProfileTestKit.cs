using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PromoBirzha.Domain.Users;
using PromoBirzha.Infrastructure.Identity;
using PromoBirzha.Infrastructure.Persistence;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Общие шаги для тестов профилей: вошедший блогер, компания, админ со вторым фактором.</summary>
internal static class ProfileTestKit
{
    public static readonly DateOnly SafeFutureDay = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3);

    public static async Task<string> SignInAsync(AuthClient client, string accountType = "blogger")
    {
        var email = await client.RegisterConfirmedAsync(accountType: accountType);
        return (await client.LoginAsync(email)).AccessToken;
    }

    /// <summary>Блогер с заполненной анкетой. Возвращает access-токен.</summary>
    public static async Task<string> BloggerWithProfileAsync(AuthClient client, string displayName = "Дилноза Каримова")
    {
        var token = await SignInAsync(client);
        var saved = await client.SendAsync(HttpMethod.Put, "/api/blogger/profile", token, new
        {
            displayName,
            niche = "Еда и рестораны",
            city = "Ташкент",
            about = "Обзоры кафе Ташкента",
        });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        return token;
    }

    public static async Task<JsonElement> AddChannelAsync(AuthClient client, string token, string platform, string handle)
    {
        var response = await client.SendAsync(HttpMethod.Post, "/api/blogger/channels", token, new
        {
            platform,
            handle,
            subscribers = 48_000,
            averageViews = 12_000,
            statsPeriodDays = 30,
            statsPostsCount = 18,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static object Price(string format, string amount, string currency = "UZS", string? cash = null) =>
        new { format, price = new { amount, currency }, pinHours = 24, keepDays = 7, note = (string?)null, cash = cash is null ? null : new { amount = cash, currency } };

    public static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    /// <summary>Админ, вошедший с кодом восстановления (amr = mfa).</summary>
    public static async Task<string> AdminWithSecondFactorAsync(ApiFactory api, AuthClient client)
    {
        var email = await client.RegisterConfirmedAsync();
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Users.SingleAsync(u => u.Email == email);
            user.ChangeRole(UserRole.Admin);
            await db.SaveChangesAsync();
        }

        var first = await client.LoginAsync(email);
        var setup = await JsonAsync(await client.SendAsync(HttpMethod.Post, "/api/auth/2fa/setup", first.AccessToken, new { password = AuthClient.Password }));
        var code = Totp.Compute(Base32.Decode(setup.GetProperty("secret").GetString()!), Totp.GetStep(DateTimeOffset.UtcNow));
        var enabled = await JsonAsync(await client.SendAsync(HttpMethod.Post, "/api/auth/2fa/enable", first.AccessToken, new { code }));
        var recovery = enabled.GetProperty("recoveryCodes")[0].GetString();

        var login = await JsonAsync(await client.PostLoginAsync(email));
        var second = await client.Http.PostAsJsonAsync("/api/auth/login/2fa", new
        {
            challengeToken = login.GetProperty("challengeToken").GetString(),
            code = recovery,
        });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        return (await AuthClient.ReadSessionAsync(second)).AccessToken;
    }
}
