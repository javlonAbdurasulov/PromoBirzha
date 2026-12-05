using Testcontainers.PostgreSql;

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
        factory.Settings["ConnectionStrings:Postgres"] = ConnectionString;
        factory.Settings["Database:MigrateOnStartup"] = "true";
        foreach (var policy in new[] { "Login", "TwoFactor", "Register", "Email", "Tokens", "Refresh", "Catalog", "Chat" })
        {
            factory.Settings[$"RateLimits:{policy}:PermitLimit"] = "10000";
            factory.Settings[$"RateLimits:{policy}:WindowSeconds"] = "60";
        }

        configure?.Invoke(factory.Settings);
        return factory;
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}
