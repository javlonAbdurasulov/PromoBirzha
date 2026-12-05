using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PromoBirzha.Application.Abstractions;
using Serilog.Core;
using Serilog.Events;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>
/// API в окружении Testing. По умолчанию все зависимости указывают на закрытый порт,
/// чтобы тесты, которым инфраструктура не нужна, не требовали Docker.
/// Перед первым обращением к фабрике можно поменять <see cref="Settings"/>.
/// Письма не уходят по SMTP, а складываются в <see cref="Emails"/>.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public CollectingSink Logs { get; } = new();

    public CapturingEmailOutbox Emails { get; } = new();

    public Dictionary<string, string?> Settings { get; } = new()
    {
        ["ConnectionStrings:Postgres"] = "Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=2",
        ["ConnectionStrings:Redis"] = "127.0.0.1:1",
        ["Infrastructure:RabbitMqUri"] = "amqp://x:x@127.0.0.1:1/",
        ["Infrastructure:MinioEndpoint"] = "http://127.0.0.1:1",

        // Сроки заказов тесты проверяют сами (IOrderService.SweepAsync), фоновая задача не мешает.
        ["Orders:BackgroundSweep"] = "false",
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(Settings));
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<ILogEventSink>(Logs);
            services.RemoveAll<IEmailOutbox>();
            services.AddSingleton<IEmailOutbox>(Emails);
        });
    }
}

public sealed class CollectingSink : ILogEventSink
{
    private readonly ConcurrentQueue<LogEvent> _events = new();

    public IReadOnlyCollection<LogEvent> Events => _events.ToArray();

    public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);
}

public sealed class CapturingEmailOutbox : IEmailOutbox
{
    private readonly ConcurrentQueue<EmailMessage> _messages = new();

    public IReadOnlyCollection<EmailMessage> Messages => _messages.ToArray();

    public void Enqueue(EmailMessage message) => _messages.Enqueue(message);

    public IReadOnlyList<EmailMessage> To(string email) =>
        Messages.Where(m => string.Equals(m.To, email, StringComparison.OrdinalIgnoreCase)).ToList();
}
