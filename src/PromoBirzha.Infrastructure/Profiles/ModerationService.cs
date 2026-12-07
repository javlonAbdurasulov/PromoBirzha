using Microsoft.EntityFrameworkCore;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Profiles;

/// <summary>
/// Модератор открывает аккаунт по ссылке, ищет код в описании и подтверждает или отклоняет.
/// Подтвердить один аккаунт площадки у двух блогеров нельзя: это держит уникальный индекс в базе.
/// </summary>
internal sealed class ModerationService(AppDbContext db, Application.Audit.IAuditLog audit, Notifications.Notifier notifier, TimeProvider time) : IModerationService
{
    public async Task<IReadOnlyList<PendingOwnershipResponse>> GetPendingOwnershipAsync(CancellationToken cancellationToken)
    {
        var rows = await db.BloggerChannels
            .AsNoTracking()
            .Where(c => c.OwnershipStatus == OwnershipStatus.Pending)
            .Join(db.BloggerProfiles, c => c.ProfileId, p => p.Id, (c, p) => new { Channel = c, p.DisplayName })
            .OrderBy(x => x.Channel.OwnershipRequestedAt)
            .Take(200)
            .ToListAsync(cancellationToken);

        return rows
            .Select(x => new PendingOwnershipResponse(
                x.Channel.Id,
                x.Channel.ProfileId,
                x.DisplayName,
                x.Channel.Platform.ToCode(),
                x.Channel.Handle,
                x.Channel.Url,
                x.Channel.OwnershipCode,
                (x.Channel.OwnershipRequestedAt ?? x.Channel.CreatedAt).UtcDateTime))
            .ToList();
    }

    public async Task<Result> ApproveOwnershipAsync(Guid moderatorId, Guid channelId, CancellationToken cancellationToken)
    {
        var channel = await db.BloggerChannels.FirstOrDefaultAsync(c => c.Id == channelId, cancellationToken);
        if (channel is null)
        {
            return Result.Failure(ProfileErrors.ChannelNotFound);
        }

        var approved = channel.ApproveOwnership(moderatorId, time.GetUtcNow());
        if (approved.IsFailure)
        {
            return approved;
        }

        audit.Record(Domain.Audit.AuditActions.OwnershipApproved, "channel", channel.Id, $"{channel.Platform} @{channel.Handle}");
        await Notifications.ProfileNotices.OwnershipApprovedAsync(db, notifier, channel, cancellationToken);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return Result.Failure(ProfileErrors.OwnershipTakenByAnother);
        }
    }

    public async Task<Result> RejectOwnershipAsync(
        Guid moderatorId,
        Guid channelId,
        RejectOwnershipRequest request,
        CancellationToken cancellationToken)
    {
        var channel = await db.BloggerChannels.FirstOrDefaultAsync(c => c.Id == channelId, cancellationToken);
        if (channel is null)
        {
            return Result.Failure(ProfileErrors.ChannelNotFound);
        }

        var rejected = channel.RejectOwnership(moderatorId, request.Reason, time.GetUtcNow());
        if (rejected.IsFailure)
        {
            return rejected;
        }

        audit.Record(Domain.Audit.AuditActions.OwnershipRejected, "channel", channel.Id, $"{channel.Platform} @{channel.Handle}. Причина: {channel.OwnershipRejectReason}");
        await Notifications.ProfileNotices.OwnershipRejectedAsync(db, notifier, channel, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
