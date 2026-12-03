using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace PromoBirzha.Infrastructure.HealthChecks;

internal sealed class RabbitMqHealthCheck(IOptions<InfrastructureOptions> options) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        using var timeout = HealthCheckTimeout.Create(cancellationToken);
        try
        {
            var factory = new ConnectionFactory
            {
                Uri = new Uri(options.Value.RabbitMqUri),
                RequestedConnectionTimeout = TimeSpan.FromSeconds(3),
                AutomaticRecoveryEnabled = false,
            };

            await using var connection = await factory.CreateConnectionAsync(timeout.Token);
            return connection.IsOpen
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("Соединение с RabbitMQ закрыто.");
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("RabbitMQ недоступен.", exception);
        }
    }
}
