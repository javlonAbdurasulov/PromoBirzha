using System.Globalization;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Payments;

/// <summary>Сумма для писем: «1 200 000 сум». Цена всегда точная, без округления.</summary>
internal static class MoneyText
{
    private static readonly NumberFormatInfo Groups = new() { NumberGroupSeparator = " ", NumberGroupSizes = [3], NumberDecimalSeparator = "," };

    public static string Format(long minorUnits, string currencyCode)
    {
        var currency = Currency.FromCode(currencyCode).Value;
        var divisor = (decimal)Math.Pow(10, currency.MinorUnitDigits);
        var value = minorUnits / divisor;
        var text = value == decimal.Truncate(value)
            ? value.ToString("#,0", Groups)
            : value.ToString("#,0.00", Groups);
        return currencyCode == "UZS" ? $"{text} сум" : $"{text} {currencyCode}";
    }
}
