using System.Text.Json.Serialization;
using PromoBirzha.Application.Common;

namespace PromoBirzha.Application.Payments;

[JsonConverter(typeof(CamelCaseEnumConverter<OperationKind>))]
public enum OperationKind
{
    /// <summary>Пополнение баланса.</summary>
    TopUp = 1,

    /// <summary>Оплата заказа — деньги заморожены до выхода поста.</summary>
    OrderPayment = 2,

    /// <summary>Возврат за заказ, который не состоялся.</summary>
    OrderRefund = 3,

    /// <summary>Заработок блогера за вышедший пост: часть цены, которая шла через сайт. Сбор — отдельной операцией.</summary>
    OrderIncome = 4,

    /// <summary>Выплата на банковский счёт.</summary>
    Payout = 5,

    /// <summary>Выплата отклонена — деньги вернулись.</summary>
    PayoutReturned = 6,

    /// <summary>Платёжная система вернула оплату пополнения — деньги ушли с баланса обратно на карту.</summary>
    TopUpRefund = 7,

    /// <summary>Фиксированный сбор платформы за размещение — списывается с баланса блогера, когда пришла оплата за пост.</summary>
    PlatformFee = 8,
}

[JsonConverter(typeof(CamelCaseEnumConverter<TopUpState>))]
public enum TopUpState
{
    Pending = 1,
    Succeeded = 2,
    Failed = 3,

    /// <summary>Оплату вернули плательщику.</summary>
    Refunded = 4,
}

/// <summary>Чем платить за пополнение. <c>sandbox</c> — без денег, только в разработке и тестах.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<PaymentMethod>))]
public enum PaymentMethod
{
    Sandbox = 1,
    Payme = 2,
    Click = 3,
}

[JsonConverter(typeof(CamelCaseEnumConverter<PayoutState>))]
public enum PayoutState
{
    Requested = 1,
    Paid = 2,
    Rejected = 3,
}

/// <summary>
/// Баланс. <c>available</c> — можно потратить или вывести. <c>inOrders</c> — у компании: заморожено в открытых заказах;
/// у блогера: придёт после выхода постов по принятым заказам (уже за вычетом сбора; наличная часть сюда не входит).
/// <c>held</c> — заморожено в заказах, где вы заказчик; <c>expected</c> — придёт по заказам, где вы исполнитель;
/// <c>inOrders</c> = их сумма (блогер может быть и тем и другим, ADR 0023).
/// <c>platformFee</c> — фиксированный сбор платформы за одно размещение, списывается с баланса блогера (ADR 0021).
/// <c>payoutsInProgress</c> — у блогера: заказанные, но ещё не отправленные выплаты.
/// </summary>
public sealed record WalletResponse(
    MoneyDto Available,
    MoneyDto InOrders,
    MoneyDto PayoutsInProgress,
    MoneyDto PlatformFee,
    MoneyDto MinTopUp,
    MoneyDto MinPayout,
    IReadOnlyList<PaymentMethod> Methods,
    MoneyDto? Held = null,
    MoneyDto? Expected = null);

/// <summary>Движение по балансу. <c>amount</c> со знаком: плюс — пришло, минус — ушло.</summary>
/// <param name="TopUpId">Для пополнения и его возврата — id пополнения: по нему фронт находит чек.</param>
public sealed record OperationResponse(
    Guid Id,
    OperationKind Kind,
    MoneyDto Amount,
    MoneyDto BalanceAfter,
    Guid? OrderId,
    DateTime CreatedAt,
    Guid? TopUpId = null);

public sealed record OperationsPageResponse(IReadOnlyList<OperationResponse> Items, int Total, int Page, int PageSize);

/// <summary><c>method</c> — чем платить; не указан — первый включённый способ (<c>methods</c> в ответе баланса).</summary>
public sealed record CreateTopUpRequest(MoneyDto Amount, PaymentMethod? Method = null);

/// <summary>
/// <c>paymentUrl</c> — куда отправить человека платить: страница Payme или Click, в тестовом режиме — страница фронта
/// с кнопкой «Оплатить». <c>receiptUrl</c> — фискальный чек оплаты на сайте налоговой, когда он зарегистрирован;
/// <c>refundReceiptUrl</c> — чек возврата.
/// </summary>
public sealed record TopUpResponse(
    Guid Id,
    MoneyDto Amount,
    TopUpState Status,
    string Provider,
    string PaymentUrl,
    DateTime CreatedAt,
    string? ReceiptUrl = null,
    string? RefundReceiptUrl = null);

/// <summary>
/// Реквизиты для выплаты на банковский счёт в Узбекистане: получатель, банк, МФО (5 цифр), расчётный счёт (20 цифр).
/// Номера карт не принимаем: хранить их нам нельзя.
/// </summary>
public sealed record PayoutRequisites(string Recipient, string BankName, string Mfo, string AccountNumber);

/// <summary><c>requestId</c> — случайный UUID с клиента: повтор того же запроса не создаёт вторую выплату.</summary>
public sealed record CreatePayoutRequest(Guid RequestId, MoneyDto Amount, PayoutRequisites Requisites);

public sealed record PayoutResponse(
    Guid Id,
    MoneyDto Amount,
    PayoutState Status,
    string Requisites,
    string? RejectReason,
    DateTime CreatedAt,
    DateTime? ProcessedAt);

/// <summary>Для сотрудника: полные реквизиты, чтобы сделать перевод в банке.</summary>
public sealed record StaffPayoutResponse(
    Guid Id,
    Guid UserId,
    string Email,
    MoneyDto Amount,
    PayoutState Status,
    PayoutRequisites Requisites,
    string? BankReference,
    string? RejectReason,
    DateTime CreatedAt,
    DateTime? ProcessedAt);

public sealed record MarkPayoutPaidRequest(string BankReference);

public sealed record RejectPayoutRequest(string Reason);

/// <summary>Сверка: сумма всех счетов ноль и остатки совпадают с проводками.</summary>
public sealed record LedgerCheckResponse(bool Balanced, long AccountsSum, int MismatchedAccounts);

/// <summary>
/// Итог сверки денег: попытки оплаты у Payme и Click ↔ пополнения ↔ проводки ↔ чеки.
/// <c>issues</c> — расхождения простым текстом; пусто — всё сошлось. <c>cleanedUp</c> — закрыто по сроку (не ошибки).
/// </summary>
public sealed record ReconciliationReportResponse(
    Guid Id,
    DateTime RanAt,
    string Trigger,
    int CheckedPayments,
    int CleanedUp,
    int IssueCount,
    IReadOnlyList<string> Issues);
