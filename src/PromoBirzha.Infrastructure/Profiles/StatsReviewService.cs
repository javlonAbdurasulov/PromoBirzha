using Microsoft.EntityFrameworkCore;
using PromoBirzha.Application.Audit;
using PromoBirzha.Application.Files;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Domain.Audit;
using PromoBirzha.Domain.Files;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Files;
using PromoBirzha.Infrastructure.Notifications;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Profiles;

/// <summary>
/// Проверка охватов по скриншотам. Подать можно только по своей подтверждённой площадке и только одну заявку за раз;
/// файлы — свои, проверенные, загруженные для статистики. Решение модератора пишется в журнал действий.
/// </summary>
internal sealed class StatsReviewService(AppDbContext db, IAuditLog audit, Notifier notifier, TimeProvider time) : IStatsReviewService
{
    public async Task<Result<StatsReviewResponse>> SubmitAsync(Guid userId, Guid channelId, SubmitStatsReviewRequest request, CancellationToken cancellationToken)
    {
        var channel = await db.BloggerChannels
            .Where(c => c.Id == channelId)
            .Join(db.BloggerProfiles.Where(p => p.UserId == userId), c => c.ProfileId, p => p.Id, (c, _) => c)
            .FirstOrDefaultAsync(cancellationToken);
        if (channel is null)
        {
            return Result.Failure<StatsReviewResponse>(ProfileErrors.ChannelNotFound);
        }

        var fileIds = (request.FileIds ?? []).Distinct().ToList();
        if (fileIds.Count is 0 or > StatsReview.MaxFiles)
        {
            return Result.Failure<StatsReviewResponse>(ProfileErrors.StatsFilesRequired(StatsReview.MaxFiles));
        }

        var stats = ChannelStats.Create(request.Subscribers, request.AverageViews, request.StatsPeriodDays, request.StatsPostsCount);
        if (stats.IsFailure)
        {
            return Result.Failure<StatsReviewResponse>(stats.Error);
        }

        if (await db.StatsReviews.AnyAsync(r => r.ChannelId == channelId && r.Status == StatsReviewStatus.Pending, cancellationToken))
        {
            return Result.Failure<StatsReviewResponse>(ProfileErrors.StatsReviewPending);
        }

        var now = time.GetUtcNow();
        var submitted = StatsReview.Submit(channel, userId, stats.Value, request.Note, now);
        if (submitted.IsFailure)
        {
            return Result.Failure<StatsReviewResponse>(submitted.Error);
        }

        var review = submitted.Value;

        // Аудитория к заявке (ADR 0030): модератор сверит её со скриншотами вместе с цифрами охвата.
        if (request.Audience is { } audienceDto)
        {
            var audience = audienceDto.ToDomain(channel.Platform);
            if (audience.IsFailure)
            {
                return Result.Failure<StatsReviewResponse>(audience.Error);
            }

            review.ClaimAudience(audience.Value);
        }

        var files = await db.StoredFiles.Where(f => fileIds.Contains(f.Id)).ToListAsync(cancellationToken);
        if (files.Count != fileIds.Count)
        {
            return Result.Failure<StatsReviewResponse>(FileErrors.NotFound);
        }

        foreach (var file in files)
        {
            var attached = file.AttachTo(userId, FilePurpose.StatsProof, review.Id, now);
            if (attached.IsFailure)
            {
                return Result.Failure<StatsReviewResponse>(attached.Error);
            }
        }

        db.StatsReviews.Add(review);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // Две вкладки подали заявку одновременно: уникальный индекс пропустил одну.
            return Result.Failure<StatsReviewResponse>(ProfileErrors.StatsReviewPending);
        }

        return Result.Success(ToResponse(review, files));
    }

    public async Task<IReadOnlyList<PendingStatsReviewResponse>> PendingAsync(CancellationToken cancellationToken)
    {
        var reviews = await db.StatsReviews.AsNoTracking()
            .Where(r => r.Status == StatsReviewStatus.Pending)
            .OrderBy(r => r.CreatedAt)
            .Take(100)
            .ToListAsync(cancellationToken);
        return await ToPendingAsync(reviews, cancellationToken);
    }

    public async Task<Result<PendingStatsReviewResponse>> GetAsync(Guid reviewId, CancellationToken cancellationToken)
    {
        var review = await db.StatsReviews.AsNoTracking().FirstOrDefaultAsync(r => r.Id == reviewId, cancellationToken);
        if (review is null)
        {
            return Result.Failure<PendingStatsReviewResponse>(ProfileErrors.StatsReviewNotFound);
        }

        var items = await ToPendingAsync([review], cancellationToken);
        return items.Count == 0 ? Result.Failure<PendingStatsReviewResponse>(ProfileErrors.StatsReviewNotFound) : Result.Success(items[0]);
    }

    public async Task<Result> ApproveAsync(Guid moderatorId, Guid reviewId, ApproveStatsReviewRequest request, CancellationToken cancellationToken)
    {
        var stats = ChannelStats.Create(request.Subscribers, request.AverageViews, request.StatsPeriodDays, request.StatsPostsCount);
        if (stats.IsFailure)
        {
            return Result.Failure(stats.Error);
        }

        if (stats.Value.AverageViews is null)
        {
            return Result.Failure(Error.Validation("stats_review.views_required", "Подтвердите средние просмотры, период и число публикаций."));
        }

        var review = await db.StatsReviews.FirstOrDefaultAsync(r => r.Id == reviewId, cancellationToken);
        var channel = review is null ? null : await db.BloggerChannels.FirstOrDefaultAsync(c => c.Id == review.ChannelId, cancellationToken);
        if (review is null || channel is null)
        {
            return Result.Failure(ProfileErrors.StatsReviewNotFound);
        }

        var approved = review.Approve(channel, stats.Value, moderatorId, time.GetUtcNow());
        if (approved.IsFailure)
        {
            return approved;
        }

        var confirmed = stats.Value;
        audit.Record(
            AuditActions.StatsApproved,
            "channel",
            channel.Id,
            $"{channel.Platform} @{channel.Handle}: подписчиков {confirmed.Subscribers}, просмотров {confirmed.AverageViews} за {confirmed.PeriodDays} дн. по {confirmed.PostsCount} публикациям");
        await ProfileNotices.StatsApprovedAsync(db, notifier, channel, cancellationToken);
        return await SaveAsync(cancellationToken);
    }

    public async Task<Result> RejectAsync(Guid moderatorId, Guid reviewId, RejectStatsReviewRequest request, CancellationToken cancellationToken)
    {
        var review = await db.StatsReviews.FirstOrDefaultAsync(r => r.Id == reviewId, cancellationToken);
        if (review is null)
        {
            return Result.Failure(ProfileErrors.StatsReviewNotFound);
        }

        var rejected = review.Reject(request.Reason, moderatorId, time.GetUtcNow());
        if (rejected.IsFailure)
        {
            return rejected;
        }

        audit.Record(AuditActions.StatsRejected, "channel", review.ChannelId, review.RejectReason);
        var rejectedChannel = await db.BloggerChannels.AsNoTracking().FirstOrDefaultAsync(c => c.Id == review.ChannelId, cancellationToken);
        if (rejectedChannel is not null)
        {
            await ProfileNotices.StatsRejectedAsync(db, notifier, rejectedChannel, review.RejectReason, cancellationToken);
        }

        return await SaveAsync(cancellationToken);
    }

    /// <summary>Последняя заявка по каждой площадке — для профиля блогера.</summary>
    internal static async Task<IReadOnlyDictionary<Guid, StatsReviewResponse>> LatestByChannelAsync(
        AppDbContext db,
        IReadOnlyCollection<Guid> channelIds,
        CancellationToken cancellationToken)
    {
        if (channelIds.Count == 0)
        {
            return new Dictionary<Guid, StatsReviewResponse>();
        }

        var reviews = await db.StatsReviews.AsNoTracking()
            .Where(r => channelIds.Contains(r.ChannelId))
            .GroupBy(r => r.ChannelId)
            .Select(g => g.OrderByDescending(r => r.CreatedAt).First())
            .ToListAsync(cancellationToken);
        var files = await FilesOfAsync(db, reviews.Select(r => r.Id).ToList(), cancellationToken);
        return reviews.ToDictionary(r => r.ChannelId, r => ToResponse(r, files[r.Id]));
    }

    private async Task<IReadOnlyList<PendingStatsReviewResponse>> ToPendingAsync(IReadOnlyList<StatsReview> reviews, CancellationToken cancellationToken)
    {
        var channelIds = reviews.Select(r => r.ChannelId).ToList();
        var channels = await db.BloggerChannels.AsNoTracking()
            .Where(c => channelIds.Contains(c.Id))
            .Join(db.BloggerProfiles, c => c.ProfileId, p => p.Id, (c, p) => new { p.DisplayName, Channel = c })
            .ToListAsync(cancellationToken);
        var files = await FilesOfAsync(db, reviews.Select(r => r.Id).ToList(), cancellationToken);
        return reviews
            .Select(r => (Review: r, Owner: channels.FirstOrDefault(c => c.Channel.Id == r.ChannelId)))
            .Where(x => x.Owner is not null)
            .Select(x => new PendingStatsReviewResponse(
                x.Review.Id,
                x.Review.ChannelId,
                x.Review.ProfileId,
                x.Owner!.DisplayName,
                x.Owner.Channel.Platform.ToCode(),
                x.Owner.Channel.Handle,
                x.Owner.Channel.Url,
                x.Owner.Channel.ToStats(),
                ToResponse(x.Review, files[x.Review.Id])))
            .ToList();
    }

    private static async Task<ILookup<Guid, StoredFile>> FilesOfAsync(AppDbContext db, IReadOnlyCollection<Guid> reviewIds, CancellationToken cancellationToken)
    {
        var files = await db.StoredFiles.AsNoTracking()
            .Where(f => f.Purpose == FilePurpose.StatsProof && f.AttachedTo != null && reviewIds.Contains(f.AttachedTo.Value))
            .OrderBy(f => f.CreatedAt)
            .ToListAsync(cancellationToken);
        return files.ToLookup(f => f.AttachedTo!.Value);
    }

    private static StatsReviewResponse ToResponse(StatsReview review, IEnumerable<StoredFile> files) => new(
        review.Id,
        review.ChannelId,
        (StatsReviewState)(int)review.Status,
        review.Subscribers,
        review.AverageViews,
        review.PeriodDays,
        review.PostsCount,
        review.Note,
        files.Where(f => f.Status == FileStatus.Ready).Select(FileService.ToAttachment).ToList(),
        review.CreatedAt.UtcDateTime,
        review.ReviewedAt?.UtcDateTime,
        review.RejectReason,
        review.Audience?.ToDto());

    private async Task<Result> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(ProfileErrors.StatsReviewNotPending);
        }
    }
}
