using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace PromoBirzha.Infrastructure.Persistence;

public static class DatabaseMigrator
{
    /// <summary>
    /// Применяет миграции. Включается настройкой Database:MigrateOnStartup — локально и в тестах.
    /// В проде миграции применяются отдельным шагом деплоя, а не каждым экземпляром API.
    /// </summary>
    public static async Task MigrateDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}
