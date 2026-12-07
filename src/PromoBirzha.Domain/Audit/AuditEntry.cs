using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Audit;

/// <summary>
/// Действие сотрудника: кто, что, над чем, когда и откуда. Журнал только пополняется —
/// в базе триггер запрещает менять и удалять строки (миграция AuditLogAppendOnly).
/// </summary>
public sealed class AuditEntry : Entity
{
    public const int ActionMaxLength = 64;
    public const int TargetTypeMaxLength = 32;
    public const int DetailsMaxLength = 2000;
    public const int IpMaxLength = 45;

    private AuditEntry()
    {
    }

    private AuditEntry(Guid? actorUserId, string actorRole, string action, string targetType, Guid targetId, string? details, string? ipAddress, DateTimeOffset now)
    {
        ActorUserId = actorUserId;
        ActorRole = actorRole;
        Action = action;
        TargetType = targetType;
        TargetId = targetId;
        Details = details;
        IpAddress = ipAddress;
        CreatedAt = now;
    }

    /// <summary>Пусто — действие системы (фоновая задача).</summary>
    public Guid? ActorUserId { get; private set; }

    public string ActorRole { get; private set; } = string.Empty;

    /// <summary>Например <c>payout.paid</c>, <c>dispute.resolved</c>. Список — <see cref="AuditActions"/>.</summary>
    public string Action { get; private set; } = string.Empty;

    public string TargetType { get; private set; } = string.Empty;

    public Guid TargetId { get; private set; }

    /// <summary>Подробности простым текстом: решение, причина, сумма. Без паролей, токенов и реквизитов.</summary>
    public string? Details { get; private set; }

    public string? IpAddress { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static AuditEntry Record(Guid? actorUserId, string actorRole, string action, string targetType, Guid targetId, string? details, string? ipAddress, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetType);
        var text = details is { Length: > DetailsMaxLength } ? details[..DetailsMaxLength] : details;
        var ip = ipAddress is { Length: > IpMaxLength } ? ipAddress[..IpMaxLength] : ipAddress;
        return new AuditEntry(actorUserId, actorRole, action, targetType, targetId, text, ip, now);
    }
}

/// <summary>Что записывается в журнал. Строки хранятся в базе — не переименовывать.</summary>
public static class AuditActions
{
    public const string PayoutPaid = "payout.paid";
    public const string PayoutRejected = "payout.rejected";
    public const string DisputeResolved = "dispute.resolved";
    public const string OwnershipApproved = "ownership.approved";
    public const string OwnershipRejected = "ownership.rejected";
    public const string StaffMessage = "order.staff_message";
    public const string StatsApproved = "stats.approved";
    public const string StatsRejected = "stats.rejected";

    /// <summary>Провайдер отменил оплату после зачисления (возврат из кабинета Payme): деньги ушли с баланса компании.</summary>
    public const string TopUpRefunded = "topup.refunded";

    /// <summary>Сверка нашла расхождение между попытками оплаты у провайдеров, пополнениями и проводками.</summary>
    public const string PaymentsDiscrepancy = "payments.discrepancy";

    /// <summary>Владелец удалил свой аккаунт: личные данные стёрты, сделки и проводки остались.</summary>
    public const string AccountDeleted = "account.deleted";

    public static readonly IReadOnlyList<string> All =
        [PayoutPaid, PayoutRejected, DisputeResolved, OwnershipApproved, OwnershipRejected, StaffMessage, StatsApproved, StatsRejected,
            TopUpRefunded, PaymentsDiscrepancy, AccountDeleted];
}
