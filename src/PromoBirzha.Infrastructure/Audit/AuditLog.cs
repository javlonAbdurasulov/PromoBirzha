using Microsoft.EntityFrameworkCore;
using PromoBirzha.Application.Audit;
using PromoBirzha.Domain.Audit;
using PromoBirzha.Infrastructure.Persistence;

namespace PromoBirzha.Infrastructure.Audit;

/// <summary>Действие системы (фоновая задача) — когда запроса пользователя нет.</summary>
public sealed class SystemAuditActor : IAuditActor
{
    public Guid? UserId => null;

    public string Role => "system";

    public string? IpAddress => null;
}

internal sealed class AuditLog(AppDbContext db, IAuditActor actor, TimeProvider time) : IAuditLog
{
    public void Record(string action, string targetType, Guid targetId, string? details) =>
        db.AuditEntries.Add(AuditEntry.Record(actor.UserId, actor.Role, action, targetType, targetId, details, actor.IpAddress, time.GetUtcNow()));
}

internal sealed class AuditReader(AppDbContext db) : IAuditReader
{
    private const int PageSize = 50;

    public async Task<AuditPageResponse> ReadAsync(AuditQuery query, CancellationToken cancellationToken)
    {
        var entries = db.AuditEntries.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Action))
        {
            entries = entries.Where(e => e.Action == query.Action);
        }

        if (query.ActorUserId is { } actorId)
        {
            entries = entries.Where(e => e.ActorUserId == actorId);
        }

        if (query.TargetId is { } targetId)
        {
            entries = entries.Where(e => e.TargetId == targetId);
        }

        if (query.From is { } from)
        {
            entries = entries.Where(e => e.CreatedAt >= from);
        }

        if (query.To is { } to)
        {
            entries = entries.Where(e => e.CreatedAt < to);
        }

        if (query.Before is { } beforeId)
        {
            var anchor = await db.AuditEntries.AsNoTracking().Where(e => e.Id == beforeId).Select(e => (DateTimeOffset?)e.CreatedAt).FirstOrDefaultAsync(cancellationToken);
            if (anchor is { } at)
            {
                entries = entries.Where(e => e.CreatedAt < at);
            }
        }

        var page = await entries
            .OrderByDescending(e => e.CreatedAt)
            .Take(PageSize + 1)
            .ToListAsync(cancellationToken);
        var actorIds = page.Where(e => e.ActorUserId != null).Select(e => e.ActorUserId!.Value).Distinct().ToList();
        var emails = await db.Users.AsNoTracking()
            .Where(u => actorIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Email, cancellationToken);
        var items = page.Take(PageSize).Select(e => new AuditEntryResponse(
            e.Id,
            e.CreatedAt,
            e.ActorUserId,
            e.ActorUserId is { } id && emails.TryGetValue(id, out var email) ? email : null,
            e.ActorRole,
            e.Action,
            e.TargetType,
            e.TargetId,
            e.Details,
            e.IpAddress)).ToList();

        return new AuditPageResponse(items, page.Count > PageSize);
    }
}
