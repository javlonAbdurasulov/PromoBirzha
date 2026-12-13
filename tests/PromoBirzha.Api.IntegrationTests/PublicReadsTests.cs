using System.Net;
using System.Net.Http.Headers;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Публичные ответы: сжатие и «304, не менялось» по ETag; кабинет — без них (ADR 0027). Нужен Docker.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Docker")]
public sealed class PublicReadsTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Catalog_answers_304_when_nothing_changed()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        // Поиск, который ничего не находит: ответ не меняется, даже если другие тесты добавляют блогеров.
        var url = $"/api/catalog/bloggers?q=nobody{Guid.NewGuid():N}";

        var first = await client.Http.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var etag = first.Headers.ETag;
        Assert.NotNull(etag);
        Assert.True(etag.IsWeak);
        Assert.True(first.Headers.CacheControl?.NoCache);

        using var again = new HttpRequestMessage(HttpMethod.Get, url);
        again.Headers.IfNoneMatch.Add(etag);
        var second = await client.Http.SendAsync(again);

        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
        Assert.Empty(await second.Content.ReadAsByteArrayAsync());
        Assert.Equal(etag, second.Headers.ETag);
    }

    [Fact]
    public async Task Changed_data_gets_a_new_etag_and_a_full_answer()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);

        var market = await client.Http.GetAsync("/api/market");
        using var stale = new HttpRequestMessage(HttpMethod.Get, "/api/market");
        stale.Headers.IfNoneMatch.Add(new EntityTagHeaderValue("\"old\"", isWeak: true));
        var answer = await client.Http.SendAsync(stale);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal(market.Headers.ETag, answer.Headers.ETag);
        Assert.NotEmpty(await answer.Content.ReadAsByteArrayAsync());
    }

    [Theory]
    [InlineData("br")]
    [InlineData("gzip")]
    public async Task Public_reads_are_compressed(string encoding)
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/market");
        request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue(encoding));
        var response = await client.Http.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(encoding, Assert.Single(response.Content.Headers.ContentEncoding));
    }

    [Fact]
    public async Task Cabinet_is_neither_compressed_nor_tagged()
    {
        await using var api = postgres.CreateApi();
        var client = new AuthClient(api);
        var token = await BloggerWithProfileAsync(client);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/blogger/profile");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("br"));
        var response = await client.Http.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(response.Content.Headers.ContentEncoding);
        Assert.Null(response.Headers.ETag);
    }
}
