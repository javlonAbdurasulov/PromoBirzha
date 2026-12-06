using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Payments;

public enum TopUpStatus
{
    /// <summary>Создано, человек ещё платит на странице провайдера.</summary>
    Pending = 1,

    Succeeded = 2,

    /// <summary>Не оплачено: провайдер отменил попытку или пополнение истекло без оплаты.</summary>
    Failed = 3,

    /// <summary>Деньги вернули плательщику (отмена оплаты у провайдера после зачисления).</summary>
    Refunded = 4,
}

/// <summary>
/// Пополнение баланса компании. Деньги зачисляются один раз — по подтверждению провайдера;
/// повторное подтверждение того же платежа ничего не меняет.
/// </summary>
public sealed class TopUp : Entity
{
    private TopUp()
    {
    }

    private TopUp(Guid userId, long amountMinor, string currency, string provider, DateTimeOffset now)
    {
        UserId = userId;
        AmountMinor = amountMinor;
        Currency = currency;
        Provider = provider;
        Status = TopUpStatus.Pending;
        CreatedAt = now;
    }

    public Guid UserId { get; private set; }

    public long AmountMinor { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    public string Provider { get; private set; } = string.Empty;

    public TopUpStatus Status { get; private set; }

    /// <summary>Номер платежа у провайдера.</summary>
    public string? ExternalId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public uint Version { get; private set; }

    public static TopUp Create(Guid userId, long amountMinor, string currency, string provider, DateTimeOffset now)
    {
        if (amountMinor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amountMinor));
        }

        return new TopUp(userId, amountMinor, currency, provider, now);
    }

    /// <summary>false — уже было зачислено или отклонено: зачислять второй раз нельзя.</summary>
    public bool MarkSucceeded(string externalId, DateTimeOffset now)
    {
        if (Status != TopUpStatus.Pending)
        {
            return false;
        }

        Status = TopUpStatus.Succeeded;
        ExternalId = externalId;
        CompletedAt = now;
        return true;
    }

    /// <summary>Возврат после зачисления. false — пополнение не было зачислено или уже возвращено.</summary>
    public bool MarkRefunded(DateTimeOffset now)
    {
        if (Status != TopUpStatus.Succeeded)
        {
            return false;
        }

        Status = TopUpStatus.Refunded;
        CompletedAt = now;
        return true;
    }

    public bool MarkFailed(DateTimeOffset now)
    {
        if (Status != TopUpStatus.Pending)
        {
            return false;
        }

        Status = TopUpStatus.Failed;
        CompletedAt = now;
        return true;
    }
}
