using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Testcontainers.PostgreSql;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>Проверка на настоящем PostgreSQL в контейнере. Нужен запущенный Docker.</summary>
[Trait("Category", "Docker")]
public sealed class PostgresHealthCheckTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    [Fact]
    public async Task Postgres_check_is_healthy_against_real_database()
    {
        await using var factory = new ApiFactory();
        factory.Settings["ConnectionStrings:Postgres"] = _postgres.GetConnectionString();

        var health = factory.Services.GetRequiredService<HealthCheckService>();
        var report = await health.CheckHealthAsync(registration => registration.Name == "postgres");

        Assert.Equal(HealthStatus.Healthy, report.Status);
    }
}
