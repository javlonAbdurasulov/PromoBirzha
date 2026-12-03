using Serilog.Events;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Каждый HTTP-запрос должен попадать в лог (а значит, и в Seq) со своим traceId.</summary>
public sealed class RequestLoggingTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Every_request_is_logged_with_path_status_and_trace_id()
    {
        await factory.CreateClient().GetAsync("/health/live?probe=request-logging");

        var logged = factory.Logs.Events.Where(e =>
            e.Properties.TryGetValue("RequestPath", out var path)
            && path is ScalarValue { Value: "/health/live" }).ToList();

        var entry = Assert.Single(logged);
        Assert.True(entry.Properties.ContainsKey("StatusCode"));
        Assert.NotNull(entry.TraceId);
    }
}
