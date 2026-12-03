using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Serilog.Events;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>
/// API в окружении Testing. По умолчанию все зависимости указывают на закрытый порт,
/// чтобы тесты, которым инфраструктура не нужна, не требовали Docker.
/// Перед первым обращением к фабрике можно поменять <see cref="Settings"/>.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public CollectingSink Logs { get; } = new();

    public Dictionary<string, string?> Settings { get; } = new()
    {
        ["ConnectionStrings:Postgres"] = "Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=2",
        ["ConnectionStrings:Redis"] = "127.0.0.1:1",
        ["Infrastructure:RabbitMqUri"] = "amqp://x:x@127.0.0.1:1/",
        ["Infrastructure:MinioEndpoint"] = "http://127.0.0.1:1",
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(Settings));
        builder.ConfigureTestServices(services => services.AddSingleton<ILogEventSink>(Logs));
    }
}

public sealed class CollectingSink : ILogEventSink
{
    private readonly ConcurrentQueue<LogEvent> _events = new();

    public IReadOnlyCollection<LogEvent> Events => _events.ToArray();

    public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);
}
