using Microsoft.EntityFrameworkCore;
using Npgsql;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Payments;

/// <summary>
/// Операция с деньгами целиком повторяется, если между чтением и записью кто-то успел изменить тот же счёт
/// или заказ (конфликт версии) или создал тот же счёт (уникальный индекс). Повтор перечитывает всё заново,
/// поэтому проверки «хватает ли денег» и «в каком статусе заказ» делаются по свежим данным.
/// </summary>
internal static class ConflictRetry
{
    private const int Attempts = 3;

    public static async Task<Result<T>> RunAsync<T>(AppDbContext db, Func<Task<Result<T>>> attempt)
    {
        for (var i = 1; ; i++)
        {
            try
            {
                return await attempt();
            }
            catch (DbUpdateException exception) when (IsConflict(exception))
            {
                db.ChangeTracker.Clear();
                if (i == Attempts)
                {
                    return Result.Failure<T>(PaymentErrors.Busy);
                }
            }
        }
    }

    public static async Task<Result> RunUnitAsync(AppDbContext db, Func<Task<Result>> attempt)
    {
        var result = await RunAsync(db, async () =>
        {
            var inner = await attempt();
            return inner.IsSuccess ? Result.Success(true) : Result.Failure<bool>(inner.Error);
        });
        return result.IsSuccess ? Result.Success() : Result.Failure(result.Error);
    }

    private static bool IsConflict(DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException
        || exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
