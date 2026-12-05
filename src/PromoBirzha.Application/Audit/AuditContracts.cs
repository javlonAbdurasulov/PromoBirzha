namespace PromoBirzha.Application.Audit;

/// <param name="ActorEmail">Почта сотрудника на момент чтения журнала; пусто — действие системы.</param>
public sealed record AuditEntryResponse(
    Guid Id,
    DateTimeOffset CreatedAt,
    Guid? ActorUserId,
    string? ActorEmail,
    string ActorRole,
    string Action,
    string TargetType,
    Guid TargetId,
    string? Details,
    string? IpAddress);

public sealed record AuditPageResponse(IReadOnlyList<AuditEntryResponse> Items, bool HasMore);

/// <summary>Фильтры журнала. Все необязательные; <see cref="Before"/> — id последней загруженной записи.</summary>
public sealed record AuditQuery(string? Action, Guid? ActorUserId, Guid? TargetId, DateTimeOffset? From, DateTimeOffset? To, Guid? Before);

/// <summary>Кто сейчас действует: сотрудник из запроса или система. Веб-слой знает пользователя и IP.</summary>
public interface IAuditActor
{
    Guid? UserId { get; }

    string Role { get; }

    string? IpAddress { get; }
}

/// <summary>Запись в журнал — в той же транзакции, что и само действие: нет действия без записи и записи без действия.</summary>
public interface IAuditLog
{
    void Record(string action, string targetType, Guid targetId, string? details);
}

public interface IAuditReader
{
    Task<AuditPageResponse> ReadAsync(AuditQuery query, CancellationToken cancellationToken);
}
