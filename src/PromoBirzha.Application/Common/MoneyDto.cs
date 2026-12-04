using System.Globalization;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Common;

/// <summary>
/// Деньги в контракте API: <c>{"amount":"100000","currency":"UZS"}</c>.
/// Сумма — строка с целым числом минимальных единиц: int64 больше 2^53 не помещается в number JavaScript.
/// Общее правило для фронта и бэка, см. раздел «Общий контракт» в роадмапе.
/// </summary>
public sealed record MoneyDto(string Amount, string Currency)
{
    public static MoneyDto From(Money money) =>
        new(money.MinorUnits.ToString(CultureInfo.InvariantCulture), money.Currency.Code);

    public Result<Money> ToMoney()
    {
        if (!long.TryParse(Amount, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var minorUnits))
        {
            return Result.Failure<Money>(MoneyErrors.InvalidAmount);
        }

        var currency = PromoBirzha.SharedKernel.Currency.FromCode(Currency);
        if (currency.IsFailure)
        {
            return Result.Failure<Money>(currency.Error);
        }

        return Result.Success(Money.Create(minorUnits, currency.Value));
    }
}
