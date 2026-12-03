using Microsoft.Extensions.DependencyInjection;
using PromoBirzha.Infrastructure.HealthChecks;

namespace PromoBirzha.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Тег проверок, которые входят в /health/ready.</summary>
    public const string ReadyTag = "ready";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        // Options pattern: конфигурация проверяется при старте, а не при первом запросе.
        services.AddOptions<InfrastructureOptions>()
            .BindConfiguration(InfrastructureOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHttpClient(MinioHealthCheck.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(3));

        // Строки подключения читаются в момент проверки, а не при регистрации:
        // так их можно подменить в тестах и через переменные окружения.
        services.AddHealthChecks()
            .AddCheck<PostgresHealthCheck>("postgres", tags: [ReadyTag])
            .AddCheck<RedisHealthCheck>("redis", tags: [ReadyTag])
            .AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: [ReadyTag])
            .AddCheck<MinioHealthCheck>("minio", tags: [ReadyTag]);

        return services;
    }
}
