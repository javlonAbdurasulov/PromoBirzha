namespace PromoBirzha.SharedKernel;

public static class MoneyErrors
{
    public static readonly Error Overflow =
        Error.Failure("money.overflow", "Сумма вышла за допустимый диапазон.");

    public static readonly Error InvalidAmount =
        Error.Validation("money.invalid_amount", "Сумма должна быть целым числом в минимальных единицах валюты.");

    public static Error UnsupportedCurrency(string? code) =>
        Error.Validation("money.unsupported_currency", $"Валюта «{code}» не поддерживается.");

    public static Error CurrencyMismatch(Currency left, Currency right) =>
        Error.Validation("money.currency_mismatch", $"Нельзя складывать и вычитать {left} и {right}.");
}
