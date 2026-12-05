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

    /// <summary>Заработок блогера за вышедший пост (уже за вычетом комиссии).</summary>
    OrderIncome = 4,

    /// <summary>Выплата на банковский счёт.</summary>
    Payout = 5,

    /// <summary>Выплата отклонена — деньги вернулись.</summary>
    PayoutReturned = 6,
}

[JsonConverter(typeof(CamelCaseEnumConverter<TopUpState>))]
public enum TopUpState
{
    Pending = 1,
    Succeeded = 2,
    Failed = 3,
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
/// у блогера: придёт после выхода постов по принятым заказам (уже за вычетом комиссии).
/// <c>payoutsInProgress</c> — у блогера: заказанные, но ещё не отправленные выплаты.
/// </summary>
public sealed record WalletResponse(
    MoneyDto Available,
    MoneyDto InOrders,
    MoneyDto PayoutsInProgress,
    decimal CommissionPercent,
    MoneyDto MinTopUp,
    MoneyDto MinPayout);

/// <summary>Движение по балансу. <c>amount</c> со знаком: плюс — пришло, минус — ушло.</summary>
public sealed record OperationResponse(
    Guid Id,
    OperationKind Kind,
    MoneyDto Amount,
    MoneyDto BalanceAfter,
    Guid? OrderId,
    DateTime CreatedAt);

public sealed record OperationsPageResponse(IReadOnlyList<OperationResponse> Items, int Total, int Page, int PageSize);

public sealed record CreateTopUpRequest(MoneyDto Amount);

/// <summary><c>paymentUrl</c> — куда отправить человека платить. В тестовом режиме это страница фронта с кнопкой «Оплатить».</summary>
public sealed record TopUpResponse(Guid Id, MoneyDto Amount, TopUpState Status, string Provider, string PaymentUrl, DateTime CreatedAt);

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
