using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Payments;

/// <summary>Коды ошибок денег. Фронт показывает текст по коду — коды не переименовываем.</summary>
public static class PaymentErrors
{
    public static readonly Error InsufficientFunds =
        Error.Conflict("payments.insufficient_funds", "На балансе не хватает денег. Пополните баланс и повторите.");

    public static readonly Error TopUpNotFound =
        Error.NotFound("payments.top_up_not_found", "Пополнение не найдено.");

    public static readonly Error TopUpNotPending =
        Error.Conflict("payments.top_up_not_pending", "Пополнение уже обработано.");

    public static readonly Error PayoutNotFound =
        Error.NotFound("payments.payout_not_found", "Заявка на выплату не найдена.");

    public static readonly Error PayoutNotRequested =
        Error.Conflict("payments.payout_already_processed", "Заявка на выплату уже обработана.");

    public static readonly Error Busy =
        Error.Conflict("payments.busy", "Баланс как раз меняется. Повторите через несколько секунд.");

    public static readonly Error SandboxDisabled =
        Error.NotFound("payments.sandbox_disabled", "Тестовая оплата выключена.");
}
