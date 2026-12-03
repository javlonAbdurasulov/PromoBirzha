using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace PromoBirzha.Infrastructure.HealthChecks;

internal sealed class MinioHealthCheck(IHttpClientFactory httpClientFactory, IOptions<InfrastructureOptions> options) : IHealthCheck
{
    public const string HttpClientName = "minio-health";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        using var timeout = HealthCheckTimeout.Create(cancellationToken);
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            var uri = new Uri(new Uri(options.Value.MinioEndpoint), "/minio/health/live");
            using var response = await client.GetAsync(uri, timeout.Token);
            return response.IsSuccessStatusCode
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy($"MinIO ответил {(int)response.StatusCode}.");
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("MinIO недоступен.", exception);
        }
    }
}
