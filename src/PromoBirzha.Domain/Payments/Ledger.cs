using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Payments;

/// <summary>Одна нога проводки: счёт и изменение его остатка.</summary>
public readonly record struct Leg(LedgerAccount Account, long Amount);

/// <summary>
/// Единственный способ двигать деньги. Проверяет, что проводка сходится в ноль и все счета в одной валюте —
/// это ошибки программиста, поэтому исключение. «Не хватает денег» — ожидаемая ситуация, поэтому Result.
/// </summary>
public static class Ledger
{
    public static Result<LedgerTransaction> Post(
        TransactionType type,
        DateTimeOffset now,
        Guid? orderId,
        Guid? referenceId,
        params Leg[] legs)
    {
        if (legs.Length < 2)
        {
            throw new ArgumentException("В проводке минимум два счёта.", nameof(legs));
        }

        if (legs.Any(leg => leg.Amount == 0))
        {
            throw new ArgumentException("Нулевые строки в проводке не пишем.", nameof(legs));
        }

        if (legs.Sum(leg => leg.Amount) != 0)
        {
            throw new InvalidOperationException("Проводка не сходится: сумма строк должна быть ноль.");
        }

        var currency = legs[0].Account.Currency;
        if (legs.Any(leg => leg.Account.Currency != currency))
        {
            throw new InvalidOperationException("Все счета проводки должны быть в одной валюте.");
        }

        foreach (var account in legs.GroupBy(leg => leg.Account))
        {
            var change = account.Sum(leg => leg.Amount);
            if (!account.Key.CanGoNegative && account.Key.Balance + change < 0)
            {
                return Result.Failure<LedgerTransaction>(PaymentErrors.InsufficientFunds);
            }
        }

        var transaction = new LedgerTransaction(type, currency, orderId, referenceId, now);
        foreach (var leg in legs)
        {
            leg.Account.Apply(leg.Amount);
            transaction.AddEntry(leg.Account, leg.Amount);
        }

        return Result.Success(transaction);
    }
}
