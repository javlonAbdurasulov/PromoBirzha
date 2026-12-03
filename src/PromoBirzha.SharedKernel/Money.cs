namespace PromoBirzha.SharedKernel;

/// <summary>
/// Деньги: целое число минимальных единиц (<see cref="long"/>) и валюта рядом.
/// Никаких double/float/decimal в расчётах. Почему — docs/adr/0001-money-as-minor-units.md.
/// </summary>
public readonly record struct Money
{
    private Money(long minorUnits, Currency currency)
    {
        MinorUnits = minorUnits;
        Currency = currency;
    }

    /// <summary>Сумма в минимальных единицах валюты (для UZS — тийины: 100 тийинов = 1 сум).</summary>
    public long MinorUnits { get; }

    public Currency Currency { get; }

    public bool IsZero => MinorUnits == 0;

    public bool IsNegative => MinorUnits < 0;

    public static Money Create(long minorUnits, Currency currency)
    {
        if (!currency.IsDefined)
        {
            throw new ArgumentException("Валюта не задана.", nameof(currency));
        }

        return new Money(minorUnits, currency);
    }

    public static Money Zero(Currency currency) => Create(0, currency);

    public Result<Money> Add(Money other) => Combine(other, static (a, b) => checked(a + b));

    public Result<Money> Subtract(Money other) => Combine(other, static (a, b) => checked(a - b));

    public Result<Money> Negate()
    {
        if (MinorUnits == long.MinValue)
        {
            return Result.Failure<Money>(MoneyErrors.Overflow);
        }

        return Result.Success(new Money(-MinorUnits, Currency));
    }

    private Result<Money> Combine(Money other, Func<long, long, long> operation)
    {
        if (other.Currency != Currency)
        {
            return Result.Failure<Money>(MoneyErrors.CurrencyMismatch(Currency, other.Currency));
        }

        try
        {
            return Result.Success(new Money(operation(MinorUnits, other.MinorUnits), Currency));
        }
        catch (OverflowException)
        {
            return Result.Failure<Money>(MoneyErrors.Overflow);
        }
    }

    public override string ToString() => $"{MinorUnits} {Currency} (минимальные единицы)";
}
