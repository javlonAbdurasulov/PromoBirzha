using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using PromoBirzha.Api.Http;

namespace PromoBirzha.Api.Security;

public sealed class FixedWindowLimit
{
    public int PermitLimit { get; set; }

    public int WindowSeconds { get; set; }
}

/// <summary>Лимиты на IP-адрес. Значения — в секции RateLimits appsettings.json.</summary>
public sealed class AuthRateLimitOptions
{
    public const string SectionName = "RateLimits";

    public FixedWindowLimit Login { get; set; } = new() { PermitLimit = 10, WindowSeconds = 60 };

    public FixedWindowLimit TwoFactor { get; set; } = new() { PermitLimit = 10, WindowSeconds = 60 };

    public FixedWindowLimit Register { get; set; } = new() { PermitLimit = 5, WindowSeconds = 600 };

    public FixedWindowLimit Email { get; set; } = new() { PermitLimit = 5, WindowSeconds = 900 };

    public FixedWindowLimit Tokens { get; set; } = new() { PermitLimit = 10, WindowSeconds = 600 };

    public FixedWindowLimit Refresh { get; set; } = new() { PermitLimit = 60, WindowSeconds = 60 };

    /// <summary>Каталог открыт без входа: лимит защищает базу от выкачивания всего списка скриптом.</summary>
    public FixedWindowLimit Catalog { get; set; } = new() { PermitLimit = 120, WindowSeconds = 60 };

    /// <summary>Сообщения в переписке заказа: живой разговор укладывается, рассылка спама — нет.</summary>
    public FixedWindowLimit Chat { get; set; } = new() { PermitLimit = 30, WindowSeconds = 60 };

    /// <summary>Начало загрузки файла: хватает на пачку скриншотов, но не на забивание хранилища.</summary>
    public FixedWindowLimit Uploads { get; set; } = new() { PermitLimit = 30, WindowSeconds = 600 };
}

/// <summary>
/// Ограничение частоты для входа, регистрации, писем и кодов. Это первая линия против перебора;
/// вторая — блокировка учётной записи после серии неудач (AuthOptions.MaxFailedLoginAttempts).
/// Ответ — 429 с Retry-After: фронт показывает ожидание, а не ошибку.
/// </summary>
public static class AuthRateLimiting
{
    public const string Login = "auth-login";
    public const string TwoFactor = "auth-2fa";
    public const string Register = "auth-register";
    public const string Email = "auth-email";
    public const string Tokens = "auth-tokens";
    public const string Refresh = "auth-refresh";
    public const string Catalog = "catalog";
    public const string Chat = "chat";
    public const string Uploads = "uploads";

    public static IServiceCollection AddAuthRateLimiting(this IServiceCollection services)
    {
        services.AddOptions<AuthRateLimitOptions>().BindConfiguration(AuthRateLimitOptions.SectionName);

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, _) =>
            {
                TimeSpan? retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var delay) ? delay : null;
                await new ProblemResult(
                        StatusCodes.Status429TooManyRequests,
                        "Слишком много запросов. Подождите и попробуйте снова.",
                        "rate_limited",
                        retryAfter: retryAfter ?? TimeSpan.FromSeconds(60))
                    .ExecuteAsync(context.HttpContext);
            };

            AddPolicy(options, Login, limits => limits.Login);
            AddPolicy(options, TwoFactor, limits => limits.TwoFactor);
            AddPolicy(options, Register, limits => limits.Register);
            AddPolicy(options, Email, limits => limits.Email);
            AddPolicy(options, Tokens, limits => limits.Tokens);
            AddPolicy(options, Refresh, limits => limits.Refresh);
            AddPolicy(options, Catalog, limits => limits.Catalog);
            AddPolicy(options, Chat, limits => limits.Chat);
            AddPolicy(options, Uploads, limits => limits.Uploads);
        });

        return services;
    }

    private static void AddPolicy(RateLimiterOptions options, string name, Func<AuthRateLimitOptions, FixedWindowLimit> select) =>
        options.AddPolicy(name, httpContext =>
        {
            var limit = select(httpContext.RequestServices.GetRequiredService<IOptions<AuthRateLimitOptions>>().Value);

            // За обратным прокси здесь окажется адрес прокси: перед продом включить ForwardedHeaders (см. BACKLOG).
            var partitionKey = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

            return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit.PermitLimit,
                Window = TimeSpan.FromSeconds(limit.WindowSeconds),
                QueueLimit = 0,
                AutoReplenishment = true,
            });
        });
}
