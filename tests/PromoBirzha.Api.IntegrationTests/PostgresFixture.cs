using Testcontainers.PostgreSql;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Testcontainers.RabbitMq;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>
/// Один PostgreSQL в контейнере на все тесты входа. Тесты коллекции идут по очереди,
/// каждый со своей почтой, поэтому друг другу не мешают. Нужен запущенный Docker.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    /// <summary>API на этой базе: миграции применяются при старте, лимиты запросов не мешают тестам.</summary>
    public ApiFactory CreateApi(Action<Dictionary<string, string?>>? configure = null)
    {
        var factory = new ApiFactory();
        Prepare(factory, ConnectionString);
        configure?.Invoke(factory.Settings);
        return factory;
    }

    internal static void Prepare(ApiFactory factory, string connectionString)
    {
        factory.Settings["ConnectionStrings:Postgres"] = connectionString;
        factory.Settings["Database:MigrateOnStartup"] = "true";
        foreach (var policy in new[] { "Login", "TwoFactor", "Register", "Email", "Tokens", "Refresh", "Catalog", "Chat", "Uploads" })
        {
            factory.Settings[$"RateLimits:{policy}:PermitLimit"] = "10000";
            factory.Settings[$"RateLimits:{policy}:WindowSeconds"] = "60";
        }
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}

/// <summary>
/// PostgreSQL, RabbitMQ и MinIO в контейнерах: события идут настоящим путём outbox → брокер → потребители,
/// файлы — в настоящее хранилище по подписанным ссылкам.
/// Повторы ускорены до секунды. Нужен запущенный Docker.
/// </summary>
public sealed class MessagingFixture : IAsyncLifetime
{
    public const string WebhookSecret = "test-webhook-secret-0123456789abcdefghijklmnop";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder()
        .WithImage("rabbitmq:4-alpine")
        .Build();

    // Тот же образ MinIO, что в docker-compose (публичные образы minio/minio удалены). Данные — во временной папке контейнера.
    private readonly IContainer _minio = new ContainerBuilder()
        .WithImage("cgr.dev/chainguard/minio:latest")
        .WithCommand("server", "/tmp/data")
        .WithEnvironment("MINIO_ROOT_USER", "promobirzha")
        .WithEnvironment("MINIO_ROOT_PASSWORD", "promobirzha_test")
        .WithPortBinding(9000, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(9000).ForPath("/minio/health/ready")))
        .Build();

    /// <summary>Адрес MinIO с машины тестов — на него же подписываются ссылки загрузки.</summary>
    public string MinioEndpoint => $"http://{_minio.Hostname}:{_minio.GetMappedPublicPort(9000)}";

    public Task InitializeAsync() => Task.WhenAll(_postgres.StartAsync(), _rabbit.StartAsync(), _minio.StartAsync());

    public async Task DisposeAsync()
    {
        await _minio.DisposeAsync();
        await _rabbit.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    public ApiFactory CreateApi(Action<Dictionary<string, string?>>? configure = null)
    {
        var factory = new ApiFactory { CaptureOutbox = false };
        PostgresFixture.Prepare(factory, _postgres.GetConnectionString());
        factory.Settings["Infrastructure:RabbitMqUri"] = _rabbit.GetConnectionString();
        factory.Settings["Infrastructure:MinioEndpoint"] = MinioEndpoint;
        factory.Settings["Messaging:Enabled"] = "true";
        factory.Settings["Messaging:PollIntervalMs"] = "100";
        factory.Settings["Messaging:RetryDelaySeconds"] = "1";
        factory.Settings["Messaging:MaxAttempts"] = "3";
        factory.Settings["Telegram:Mode"] = "Webhook";
        factory.Settings["Telegram:BotToken"] = "123456:test-token";
        factory.Settings["Telegram:BotUsername"] = "promobirzha_test_bot";
        factory.Settings["Telegram:WebhookSecret"] = WebhookSecret;
        configure?.Invoke(factory.Settings);
        return factory;
    }
}

[CollectionDefinition(Name)]
public sealed class MessagingCollection : ICollectionFixture<MessagingFixture>
{
    public const string Name = "messaging";
}
