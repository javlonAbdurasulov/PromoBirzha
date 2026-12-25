using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using PromoBirzha.Api.Auth;
using PromoBirzha.Api.Catalog;
using PromoBirzha.Api.Files;
using PromoBirzha.Api.Http;
using PromoBirzha.Api.Observability;
using PromoBirzha.Api.Notifications;
using PromoBirzha.Api.Orders;
using PromoBirzha.Api.Payments;
using PromoBirzha.Api.Profiles;
using PromoBirzha.Api.Saved;
using PromoBirzha.Api.Security;
using PromoBirzha.Api.Stats;
using PromoBirzha.Api.Offers;
using PromoBirzha.Api.Tasks;
using PromoBirzha.Application;
using PromoBirzha.Infrastructure;
using PromoBirzha.Infrastructure.Logging;
using PromoBirzha.Infrastructure.Persistence;
using Serilog;

AspNetCoreActivities.EnsureCreated();

var builder = WebApplication.CreateBuilder(args);

// Логи: конфигурация из appsettings (Console + Seq), маскирование секретов последним энричером.
// preserveStaticLogger: каждый хост пишет в свой логгер, а не в общий статический Log.Logger
// (иначе параллельные тестовые хосты перехватывают логи друг друга).
builder.Services.AddSerilog(
    (services, logger) => logger
        .ReadFrom.Configuration(services.GetRequiredService<IConfiguration>())
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .Enrich.With(new SensitiveDataMaskingEnricher()),
    preserveStaticLogger: true);

// Ошибки: ProblemDetails (RFC 9457) с traceId, по которому запрос ищется в Seq.
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
{
    context.ProblemDetails.Extensions["traceId"] =
        Activity.Current?.TraceId.ToHexString() ?? context.HttpContext.TraceIdentifier;
});

builder.Services.AddOpenApi();
builder.Services.AddApplication();
builder.Services.AddInfrastructure();
builder.Services.AddAuthorizationPolicies();
builder.Services.AddAuthRateLimiting();
builder.Services.AddFrontendCors(builder.Configuration);
builder.Services.AddPublicReads();

// Переписка и статусы заказов в реальном времени. Один экземпляр API; несколько — через Redis-backplane (BACKLOG).
builder.Services.AddSignalR();
builder.Services.AddSingleton<HubOrderRealtime>();
builder.Services.AddSingleton<PromoBirzha.Application.Abstractions.IOrderRealtime>(provider => provider.GetRequiredService<HubOrderRealtime>());
builder.Services.AddSingleton<PromoBirzha.Application.Notifications.INotificationRealtime>(provider => provider.GetRequiredService<HubOrderRealtime>());

// Журнал действий: кто из сотрудников действует и откуда — из текущего запроса.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<PromoBirzha.Application.Audit.IAuditActor, PromoBirzha.Api.Notifications.HttpAuditActor>();

var app = builder.Build();

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await app.Services.MigrateDatabaseAsync();
}

if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("DemoData:Seed"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
}

app.UseExceptionHandler();
app.UseStatusCodePages();
// Явно передаём логгер хоста: по умолчанию middleware пишет в статический Log.Logger,
// который при preserveStaticLogger: true никуда не ведёт.
app.UseSerilogRequestLogging(options => options.Logger = app.Services.GetRequiredService<Serilog.ILogger>());

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
// Сжатие и «304, не менялось» — только для публичного чтения: каталог, профиль, отзывы, рынок (ADR 0027).
app.UsePublicReads();

if (!app.Environment.IsProduction())
{
    app.MapOpenApi();
}

// live — процесс жив (без зависимостей), ready — готов принимать трафик (все зависимости отвечают).
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains(PromoBirzha.Infrastructure.DependencyInjection.ReadyTag),
});

app.MapAuthEndpoints();
app.MapProfileEndpoints();
app.MapPortfolioEndpoints();
app.MapCatalogEndpoints();
app.MapPaymentEndpoints();
app.MapProviderEndpoints();
app.MapOrderTrustEndpoints();
app.MapAdTaskEndpoints();
app.MapOfferEndpoints();
app.MapPitchEndpoints();
app.MapPersonalPriceEndpoints();
app.MapMyBloggersEndpoints();
app.MapNotificationEndpoints();
app.MapFileEndpoints();
app.MapStatsEndpoints();
app.MapHub<OrderHub>(OrderHub.Path);

if (app.Environment.IsEnvironment("Testing"))
{
    // Только для интеграционных тестов: проверка, что 500 не раскрывает детали, а traceId есть в логе.
    app.MapGet("/_test/throw", IResult () => throw new InvalidOperationException("secret-internal-detail"))
        .ExcludeFromDescription();
}

app.Run();

public partial class Program
{
}
