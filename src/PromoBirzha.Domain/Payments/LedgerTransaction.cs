using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Payments;

/// <summary>Что за движение денег. Хранится строкой — не переименовывать.</summary>
public enum TransactionType
{
    /// <summary>Пополнение кошелька компании через провайдера.</summary>
    TopUp = 1,

    /// <summary>Оплата заказа: кошелёк компании → эскроу заказа.</summary>
    OrderHold = 2,

    /// <summary>Возврат: эскроу → кошелёк компании (отказ, отмена, истёк срок ответа).</summary>
    OrderRefund = 3,

    /// <summary>Пост вышел: эскроу → кошелёк блогера (у старых заказов — ещё процентная комиссия платформе).</summary>
    OrderRelease = 4,

    /// <summary>Блогер заказал выплату: кошелёк → выплаты в работе.</summary>
    PayoutRequest = 5,

    /// <summary>Деньги ушли в банк: выплаты в работе → внешний мир.</summary>
    PayoutPaid = 6,

    /// <summary>Выплату отклонили: выплаты в работе → кошелёк блогера.</summary>
    PayoutReturned = 7,

    /// <summary>Провайдер вернул оплату пополнения: кошелёк компании → внешний мир.</summary>
    TopUpRefund = 8,

    /// <summary>Фиксированный сбор платформы за размещение: кошелёк блогера → доход платформы (ADR 0021).</summary>
    PlatformFee = 9,
}

/// <summary>Проводка: одно движение денег, сумма строк всегда ноль. Не меняется после записи.</summary>
public sealed class LedgerTransaction : Entity
{
    private readonly List<LedgerEntry> _entries = [];

    private LedgerTransaction()
    {
    }

    internal LedgerTransaction(TransactionType type, string currency, Guid? orderId, Guid? referenceId, DateTimeOffset now)
    {
        Type = type;
        Currency = currency;
        OrderId = orderId;
        ReferenceId = referenceId;
        CreatedAt = now;
    }

    public TransactionType Type { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    public Guid? OrderId { get; private set; }

    /// <summary>Пополнение или выплата, к которой относится проводка.</summary>
    public Guid? ReferenceId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public IReadOnlyList<LedgerEntry> Entries => _entries;

    internal void AddEntry(LedgerAccount account, long amount) =>
        _entries.Add(new LedgerEntry(Id, account.Id, amount, account.Balance));
}

/// <summary>Строка проводки: на сколько изменился один счёт и какой стал остаток.</summary>
public sealed class LedgerEntry : Entity
{
    private LedgerEntry()
    {
    }

    internal LedgerEntry(Guid transactionId, Guid accountId, long amount, long balanceAfter)
    {
        TransactionId = transactionId;
        AccountId = accountId;
        Amount = amount;
        BalanceAfter = balanceAfter;
    }

    public Guid TransactionId { get; private set; }

    public Guid AccountId { get; private set; }

    /// <summary>Плюс — приход на счёт, минус — расход. В минимальных единицах.</summary>
    public long Amount { get; private set; }

    public long BalanceAfter { get; private set; }
}
