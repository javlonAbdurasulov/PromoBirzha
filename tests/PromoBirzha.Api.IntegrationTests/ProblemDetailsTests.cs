using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Serilog.Events;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>DoD фазы 0: любая ошибка API несёт traceId, который находится в логе.</summary>
public sealed class ProblemDetailsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private HttpClient CreateClient()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    [Fact]
    public async Task Unknown_route_returns_problem_details_with_trace_id()
    {
        var response = await CreateClient().GetAsync("/does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Matches("^[0-9a-f]{32}$", await ReadTraceIdAsync(response));
    }

    [Fact]
    public async Task Unhandled_exception_hides_details_and_its_trace_id_is_in_the_log()
    {
        var response = await CreateClient().GetAsync("/_test/throw");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("secret-internal-detail", body);
        Assert.DoesNotContain("InvalidOperationException", body);

        var traceId = await ReadTraceIdAsync(response);
        Assert.Contains(factory.Logs.Events, e =>
            e.Level >= LogEventLevel.Error && e.TraceId?.ToHexString() == traceId);
    }

    private static async Task<string> ReadTraceIdAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(document.RootElement.TryGetProperty("traceId", out var traceId), "В ответе нет traceId.");
        return traceId.GetString() ?? string.Empty;
    }
}
