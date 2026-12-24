using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Orders;

namespace PromoBirzha.Infrastructure.Orders;

/// <summary>
/// Раз в минуту: возвращает деньги за заказы, на которые блогер не ответил, и отдаёт блогеру оплату за посты,
/// которые компания не подтвердила вовремя; напоминает блогерам об отчёте (ADR 0038). На нескольких экземплярах API безопасно: переходы защищены версией строки.
/// </summary>
internal sealed partial class OrderLifecycleWorker(
    IServiceScopeFactory scopes,
    IOptions<OrdersOptions> options,
    ILogger<OrderLifecycleWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.BackgroundSweep)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.SweepIntervalSeconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var processed = await scope.ServiceProvider.GetRequiredService<IOrderService>().SweepAsync(stoppingToken);
                if (processed > 0)
                {
                    LogProcessed(logger, processed);
                }

                var reminded = await scope.ServiceProvider.GetRequiredService<IAdReportService>().RemindAsync(stoppingToken);
                if (reminded > 0)
                {
                    LogReminded(logger, reminded);
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogFailed(logger, exception);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Сроки заказов: обработано {Count}.")]
    private static partial void LogProcessed(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Отчёты по рекламе: напомнили {Count}.")]
    private static partial void LogReminded(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Сроки заказов: обход упал, повторим через минуту.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
