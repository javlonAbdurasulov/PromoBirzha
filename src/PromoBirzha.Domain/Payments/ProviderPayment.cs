using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Payments;

/// <summary>Платёжная система. Хранится строкой — не переименовывать.</summary>
public enum PaymentProvider
{
    Payme = 1,
    Click = 2,
}

/// <summary>
/// Состояние попытки оплаты. Числа совпадают с состояниями транзакции Payme (1, 2, -1, -2) — их же отдаём Payme.
/// </summary>
public enum ProviderPaymentState
{
    /// <summary>Создана, деньги ещё не списаны (Payme: 1, Click: после Prepare).</summary>
    Created = 1,

    /// <summary>Оплачена, пополнение зачислено (Payme: 2, Click: после Complete).</summary>
    Performed = 2,

    /// <summary>Отменена до оплаты (Payme: -1).</summary>
    Cancelled = -1,

    /// <summary>Отменена после оплаты — деньги вернули (Payme: -2).</summary>
    CancelledAfterPerform = -2,
}

/// <summary>Причины отмены — числа как у Payme; для Click — свои (см. константы).</summary>
public static class CancelReasons
{
    /// <summary>Payme: ошибка при списании в процессинге.</summary>
    public const int DebitFailed = 2;

    /// <summary>Payme: отмена по таймауту (12 часов без оплаты).</summary>
    public const int Timeout = 4;

    /// <summary>Payme: возврат.</summary>
    public const int Refund = 5;

    /// <summary>Наша: Click прислал новую попытку для того же пополнения — старая больше не нужна.</summary>
    public const int Superseded = 101;

    /// <summary>Наша: Click сообщил об ошибке списания в Complete.</summary>
    public const int ClickFailed = 102;
}

/// <summary>
/// Одна попытка оплатить пополнение у платёжной системы: транзакция Payme или Click.
/// Пополнение зачисляется один раз — когда попытка переходит в <see cref="ProviderPaymentState.Performed"/>.
/// Номер <see cref="Number"/> — наш короткий идентификатор: Click требует целое число (merchant_prepare_id),
/// Payme показывает его в кабинете как номер транзакции.
/// </summary>
public sealed class ProviderPayment : Entity
{
    public const int ExternalIdMaxLength = 64;

    /// <summary>Payme отменяет транзакцию, если за 12 часов её не провели.</summary>
    public static readonly TimeSpan PaymeTimeout = TimeSpan.FromHours(12);

    private ProviderPayment()
    {
    }

    private ProviderPayment(
        PaymentProvider provider,
        string externalId,
        long? externalPaymentId,
        Guid topUpId,
        long amountMinor,
        DateTimeOffset? providerTime,
        DateTimeOffset now)
    {
        Provider = provider;
        ExternalId = externalId;
        ExternalPaymentId = externalPaymentId;
        TopUpId = topUpId;
        AmountMinor = amountMinor;
        ProviderTime = providerTime;
        State = ProviderPaymentState.Created;
        CreatedAt = now;
    }

    /// <summary>Наш номер попытки (последовательность в базе).</summary>
    public long Number { get; private set; }

    public PaymentProvider Provider { get; private set; }

    /// <summary>Id у провайдера: транзакция Payme (24 символа) или click_trans_id.</summary>
    public string ExternalId { get; private set; } = string.Empty;

    /// <summary>Click: номер платежа (click_paydoc_id) — по нему регистрируется чек.</summary>
    public long? ExternalPaymentId { get; private set; }

    public Guid TopUpId { get; private set; }

    public long AmountMinor { get; private set; }

    /// <summary>Payme: время создания транзакции на стороне Payme — по нему отбирает GetStatement.</summary>
    public DateTimeOffset? ProviderTime { get; private set; }

    public ProviderPaymentState State { get; private set; }

    public int? CancelReason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? PerformedAt { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public uint Version { get; private set; }

    public static ProviderPayment Create(
        PaymentProvider provider,
        string externalId,
        long? externalPaymentId,
        Guid topUpId,
        long amountMinor,
        DateTimeOffset? providerTime,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(externalId);
        if (externalId.Length > ExternalIdMaxLength)
        {
            throw new ArgumentOutOfRangeException(nameof(externalId));
        }

        if (amountMinor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amountMinor));
        }

        return new ProviderPayment(provider, externalId, externalPaymentId, topUpId, amountMinor, providerTime, now);
    }

    /// <summary>Payme: транзакция в состоянии 1 дольше 12 часов уже не может быть проведена.</summary>
    public bool IsTimedOut(DateTimeOffset now) => State == ProviderPaymentState.Created && now - CreatedAt > PaymeTimeout;

    /// <summary>false — уже не в состоянии «создана».</summary>
    public bool Perform(DateTimeOffset now)
    {
        if (State != ProviderPaymentState.Created)
        {
            return false;
        }

        State = ProviderPaymentState.Performed;
        PerformedAt = now;
        return true;
    }

    /// <summary>Отмена до оплаты. false — уже проведена или отменена.</summary>
    public bool Cancel(int reason, DateTimeOffset now)
    {
        if (State != ProviderPaymentState.Created)
        {
            return false;
        }

        State = ProviderPaymentState.Cancelled;
        CancelReason = reason;
        CancelledAt = now;
        return true;
    }

    /// <summary>Отмена после оплаты (возврат). Списать деньги с баланса — забота вызывающего, до этого вызова.</summary>
    public bool CancelAfterPerform(int reason, DateTimeOffset now)
    {
        if (State != ProviderPaymentState.Performed)
        {
            return false;
        }

        State = ProviderPaymentState.CancelledAfterPerform;
        CancelReason = reason;
        CancelledAt = now;
        return true;
    }
}
