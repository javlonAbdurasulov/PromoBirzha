using PromoBirzha.Api.Auth;

namespace PromoBirzha.Api.Security;

/// <summary>
/// CORS только для адресов фронта из Cors:AllowedOrigins и только с теми заголовками, что нужны API.
/// Локально фронт ходит через прокси Vite (тот же origin), CORS там не участвует.
/// </summary>
public static class CorsSetup
{
    public static IServiceCollection AddFrontendCors(this IServiceCollection services, IConfiguration configuration)
    {
        var origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];

        services.AddCors(options => options.AddDefaultPolicy(policy =>
        {
            if (origins.Length == 0)
            {
                return;
            }

            policy.WithOrigins(origins)
                .AllowCredentials()
                .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
                .WithHeaders("Content-Type", "Authorization", CsrfProtection.HeaderName, "Idempotency-Key", "If-Match", "X-Requested-With", "X-SignalR-User-Agent", PromoBirzha.Api.Stats.StatsEndpoints.PrefetchHeader)
                .WithExposedHeaders("Retry-After", "ETag");
        }));

        return services;
    }
}
