namespace PromoBirzha.SharedKernel;

/// <summary>
/// Валюта по ISO 4217 с числом знаков после запятой.
/// Сейчас платформа работает только в сумах (UZS). Новая валюта добавляется одной строкой в <see cref="Supported"/>,
/// остальной код от количества валют не зависит.
/// </summary>
public readonly record struct Currency
{
    private Currency(string code, int minorUnitDigits)
    {
        Code = code;
        MinorUnitDigits = minorUnitDigits;
    }

    /// <summary>Код ISO 4217, например <c>UZS</c>.</summary>
    public string Code { get; }

    /// <summary>Число знаков после запятой по ISO 4217 (для UZS — 2, тийины).</summary>
    public int MinorUnitDigits { get; }

    /// <summary><c>false</c> для <c>default(Currency)</c>.</summary>
    public bool IsDefined => !string.IsNullOrEmpty(Code);

    public static readonly Currency UZS = new("UZS", 2);

    private static readonly Dictionary<string, Currency> Supported = new(StringComparer.Ordinal)
    {
        [UZS.Code] = UZS,
    };

    public static IReadOnlyCollection<Currency> All => Supported.Values;

    public static Result<Currency> FromCode(string? code)
    {
        if (code is not null && Supported.TryGetValue(code, out var currency))
        {
            return Result.Success(currency);
        }

        return Result.Failure<Currency>(MoneyErrors.UnsupportedCurrency(code));
    }

    public override string ToString() => IsDefined ? Code : "<не задана>";
}
