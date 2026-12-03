using System.Collections.Concurrent;
using PromoBirzha.Infrastructure.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace PromoBirzha.UnitTests;

/// <summary>DoD фазы 0: в логах нет токенов и паролей.</summary>
public sealed class SensitiveDataMaskingTests
{
    private sealed class CollectingSink : ILogEventSink
    {
        private readonly ConcurrentQueue<LogEvent> _events = new();

        public IReadOnlyCollection<LogEvent> Events => _events.ToArray();

        public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);
    }

    private static string LogAndRender(string template, params object?[] values)
    {
        var sink = new CollectingSink();
        using (var logger = new LoggerConfiguration()
                   .Enrich.With(new SensitiveDataMaskingEnricher())
                   .WriteTo.Sink(sink)
                   .CreateLogger())
        {
            logger.Information(template, values);
        }

        var logEvent = Assert.Single(sink.Events);
        return logEvent.RenderMessage();
    }

    [Fact]
    public void Masks_properties_with_sensitive_names()
    {
        var rendered = LogAndRender("Вход {Email} с паролем {Password}", "ivan@example.com", "S3cret-pass");

        Assert.DoesNotContain("ivan@example.com", rendered);
        Assert.DoesNotContain("S3cret-pass", rendered);
    }

    [Fact]
    public void Masks_jwt_and_bearer_inside_any_text()
    {
        const string jwt = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0In0.c2lnbmF0dXJlLXRlc3Q";

        var rendered = LogAndRender("Заголовок {Header}, отдельно {Raw}", "Bearer " + jwt, jwt);

        Assert.DoesNotContain("eyJ", rendered);
    }

    [Fact]
    public void Masks_access_token_in_query_but_keeps_other_parameters()
    {
        var rendered = LogAndRender("Запрос {Url}", "/hubs/chat?access_token=abc.def.ghi&dealId=42");

        Assert.DoesNotContain("abc.def.ghi", rendered);
        Assert.Contains("dealId=42", rendered);
    }

    [Fact]
    public void Masks_nested_destructured_objects()
    {
        var request = new { Login = "ivan", RefreshToken = "rt-123456", Payout = new { CardNumber = "8600123412341234" } };

        var rendered = LogAndRender("Запрос {@Request}", request);

        Assert.DoesNotContain("rt-123456", rendered);
        Assert.DoesNotContain("8600123412341234", rendered);
        Assert.Contains("ivan", rendered);
    }

    [Fact]
    public void Masks_phone_numbers_in_text()
    {
        var rendered = LogAndRender("Сообщение {Text}", "звоните +998 90 123-45-67");

        Assert.DoesNotContain("123-45-67", rendered);
    }

    [Fact]
    public void Leaves_ordinary_data_untouched()
    {
        var orderId = Guid.CreateVersion7();

        var rendered = LogAndRender("Заказ {OrderId} на {Amount} создан", orderId, 1_500_000);

        Assert.Contains(orderId.ToString(), rendered);
        Assert.Contains("1500000", rendered);
    }
}
