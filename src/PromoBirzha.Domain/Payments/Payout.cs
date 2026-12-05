using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Payments;

public enum PayoutStatus
{
    /// <summary>Деньги списаны с кошелька и ждут перевода.</summary>
    Requested = 1,

    Paid = 2,

    /// <summary>Отклонено — деньги вернулись в кошелёк.</summary>
    Rejected = 3,
}

/// <summary>
/// Выплата блогеру на банковский счёт. Реквизиты хранятся зашифрованными (Data Protection),
/// в открытом виде — только маска для списков: «Счёт •••• 4821, Kapitalbank».
/// </summary>
public sealed class Payout : Entity
{
    public const int MaxRejectReasonLength = 300;
    public const int MaxBankReferenceLength = 100;

    private Payout()
    {
    }

    private Payout(Guid userId, long amountMinor, string currency, string protectedRequisites, string maskedRequisites, Guid requestId, DateTimeOffset now)
    {
        UserId = userId;
        AmountMinor = amountMinor;
        Currency = currency;
        ProtectedRequisites = protectedRequisites;
        MaskedRequisites = maskedRequisites;
        RequestId = requestId;
        Status = PayoutStatus.Requested;
        CreatedAt = now;
    }

    public Guid UserId { get; private set; }

    public long AmountMinor { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    public string ProtectedRequisites { get; private set; } = string.Empty;

    public string MaskedRequisites { get; private set; } = string.Empty;

    /// <summary>Ключ повтора от клиента: двойной клик не создаёт две выплаты.</summary>
    public Guid RequestId { get; private set; }

    public PayoutStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ProcessedAt { get; private set; }

    public Guid? ProcessedBy { get; private set; }

    /// <summary>Номер платёжного поручения в банке.</summary>
    public string? BankReference { get; private set; }

    public string? RejectReason { get; private set; }

    public uint Version { get; private set; }

    public static Payout Request(
        Guid userId,
        long amountMinor,
        string currency,
        string protectedRequisites,
        string maskedRequisites,
        Guid requestId,
        DateTimeOffset now) =>
        amountMinor > 0
            ? new Payout(userId, amountMinor, currency, protectedRequisites, maskedRequisites, requestId, now)
            : throw new ArgumentOutOfRangeException(nameof(amountMinor));

    public bool MarkPaid(Guid staffId, string bankReference, DateTimeOffset now)
    {
        if (Status != PayoutStatus.Requested)
        {
            return false;
        }

        Status = PayoutStatus.Paid;
        BankReference = bankReference;
        ProcessedBy = staffId;
        ProcessedAt = now;
        return true;
    }

    public bool Reject(Guid staffId, string reason, DateTimeOffset now)
    {
        if (Status != PayoutStatus.Requested)
        {
            return false;
        }

        Status = PayoutStatus.Rejected;
        RejectReason = reason;
        ProcessedBy = staffId;
        ProcessedAt = now;
        return true;
    }
}
