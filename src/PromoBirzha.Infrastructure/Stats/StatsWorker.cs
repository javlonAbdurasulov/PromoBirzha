using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Catalog;

namespace PromoBirzha.Infrastructure.Stats;

/// <summary>
/// Фон (ADR 0028): раз в Stats:RefreshMinutes пересчитывает снимок статистики, а раз в Stats:WarmSeconds
/// прогревает кэш самых частых страниц каталога — первая страница каждой площадки и блогеры на главной
/// отдаются из Redis даже первому посетителю после изменения профилей.
/// </summary>
internal sealed partial class StatsWorker(
    StatsSnapshotStore snapshots,
    IServiceScopeFactory scopes,
    IOptions<StatsOptions> options,
    TimeProvider time,
    ILogger<StatsWorker> logger) : BackgroundService
{
    /// <summary>Те же запросы, что шлёт фронт: каталог по умолчанию (по 20) и блогеры на главной (по 4).</summary>
    private static readonly CatalogQuery[] WarmQueries =
    [
        new() { Platform = "telegram" },
        new() { Platform = "instagram" },
        new() { Platform = "tikTok" },
        new() { Platform = "youTube" },
        new() { Platform = "telegram", Format = "post", PageSize = "4" },
    ];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.BackgroundRefresh)
        {
            return;
        }

        var refreshEvery = TimeSpan.FromMinutes(Math.Max(1, options.Value.RefreshMinutes));
        var refreshedAt = DateTimeOffset.MinValue;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.WarmSeconds), time);
        do
        {
            try
            {
                if (time.GetUtcNow() - refreshedAt >= refreshEvery)
                {
                    await snapshots.RefreshAsync(stoppingToken);
                    refreshedAt = time.GetUtcNow();
                }

                await WarmAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogFailed(logger, exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task WarmAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<ICatalogService>();
        foreach (var query in WarmQueries)
        {
            // Площадку без рекламы на рынке сервис отклонит — это не ошибка прогрева.
            await catalog.SearchAsync(query, cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Статистика: пересчёт или прогрев кэша не удался, повторим в следующий раз.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
