using System.Net;
using System.Text.Json;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>
/// Блогеры для тестов каталога. База общая для всей коллекции, поэтому у каждого теста свой маркер
/// в имени блогера — поиск по нему (q=маркер) видит только блогеров этого теста.
/// </summary>
internal static class CatalogTestKit
{
    public static string NewMarker() => "kt" + Guid.NewGuid().ToString("N")[..10];

    public sealed record Blogger(string Token, string ProfileId, string ChannelId);

    public static async Task<Blogger> BloggerAsync(
        AuthClient client,
        string name,
        string handle,
        long subscribers,
        long? averageViews,
        string? priceAmount,
        string platform = "telegram",
        string format = "post",
        string city = "Ташкент",
        DateOnly? freeDay = null,
        string[]? topics = null)
    {
        var token = await SignInAsync(client);
        var saved = await client.SendAsync(HttpMethod.Put, "/api/blogger/profile", token, new
        {
            displayName = name,
            niche = "Еда и рестораны",
            city,
            about = (string?)null,
            topics,
        });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var profileId = (await JsonAsync(saved)).GetProperty("id").GetString()!;

        var channelId = await ChannelAsync(client, token, platform, handle, subscribers, averageViews);
        if (priceAmount is not null)
        {
            await PriceAsync(client, token, channelId, format, priceAmount);
        }

        if (freeDay is { } day)
        {
            var calendar = await client.SendAsync(HttpMethod.Put, "/api/blogger/availability", token, new
            {
                ranges = new[] { new { from = Day(day), to = Day(day.AddDays(1)) } },
            });
            Assert.Equal(HttpStatusCode.OK, calendar.StatusCode);
        }

        return new Blogger(token, profileId, channelId);
    }

    public static async Task<string> ChannelAsync(AuthClient client, string token, string platform, string handle, long subscribers, long? averageViews)
    {
        var response = await client.SendAsync(HttpMethod.Post, "/api/blogger/channels", token, new
        {
            platform,
            handle,
            subscribers,
            averageViews,
            statsPeriodDays = averageViews is null ? (int?)null : 30,
            statsPostsCount = averageViews is null ? (int?)null : 20,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("id").GetString()!;
    }

    public static async Task PriceAsync(AuthClient client, string token, string channelId, string format, string amount)
    {
        var response = await client.SendAsync(HttpMethod.Put, $"/api/blogger/channels/{channelId}/prices", token, new
        {
            prices = new[] { Price(format, amount) },
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    public static async Task ApproveOwnershipAsync(AuthClient client, Blogger blogger, string adminToken)
    {
        var check = await client.SendAsync(HttpMethod.Post, $"/api/blogger/channels/{blogger.ChannelId}/ownership-check", blogger.Token);
        Assert.Equal(HttpStatusCode.OK, check.StatusCode);
        var approve = await client.SendAsync(HttpMethod.Post, $"/api/moderation/ownership/{blogger.ChannelId}/approve", adminToken);
        Assert.Equal(HttpStatusCode.NoContent, approve.StatusCode);
    }

    public static async Task<JsonElement> SearchAsync(AuthClient client, string query)
    {
        var response = await client.Http.GetAsync("/api/catalog/bloggers?" + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await JsonAsync(response);
    }

    public static List<string> Names(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("displayName").GetString()!).ToList();

    public static string Day(DateOnly day) => day.ToString("yyyy-MM-dd");
}
