using PromoBirzha.Domain.Abstractions;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Profiles;

public enum StatsReviewStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
}

/// <summary>
/// Заявка на проверку охватов по скриншотам: блогер прикладывает скриншоты или запись экрана статистики
/// и цифры, модератор сверяет и подтверждает (может поправить) или отклоняет с причиной.
/// Файлы заявки — <see cref="Files.StoredFile"/> с целью StatsProof, прикреплённые к её Id.
/// </summary>
public sealed class StatsReview : Entity
{
    public const int MaxFiles = 10;
    public const int NoteMaxLength = 500;
    public const int ReasonMaxLength = 300;

    private StatsReview()
    {
    }

    private StatsReview(Guid channelId, Guid profileId, Guid bloggerUserId, ChannelStats claimed, string? note, DateTimeOffset now)
    {
        ChannelId = channelId;
        ProfileId = profileId;
        BloggerUserId = bloggerUserId;
        Subscribers = claimed.Subscribers;
        AverageViews = claimed.AverageViews;
        PeriodDays = claimed.PeriodDays;
        PostsCount = claimed.PostsCount;
        Note = note;
        Status = StatsReviewStatus.Pending;
        CreatedAt = now;
    }

    public Guid ChannelId { get; private set; }

    public Guid ProfileId { get; private set; }

    public Guid BloggerUserId { get; private set; }

    /// <summary>Цифры, которые блогер просит подтвердить.</summary>
    public long Subscribers { get; private set; }

    public long? AverageViews { get; private set; }

    public int? PeriodDays { get; private set; }

    public int? PostsCount { get; private set; }

    /// <summary>Пояснение блогера модератору: где на скриншоте что.</summary>
    public string? Note { get; private set; }

    public StatsReviewStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ReviewedAt { get; private set; }

    public Guid? ReviewedBy { get; private set; }

    public string? RejectReason { get; private set; }

    /// <summary>Версия строки (xmin): два модератора не решат одну заявку дважды.</summary>
    public uint Version { get; private set; }

    public ChannelStats Claimed => new(Subscribers, AverageViews, PeriodDays, PostsCount);

    /// <summary>Аудитория, которую блогер приложил к заявке (ADR 0030); null — только цифры охвата.</summary>
    public ChannelAudience? Audience { get; private set; }

    /// <summary>Приложить аудиторию к новой заявке — модератор сверит её вместе с цифрами.</summary>
    public void ClaimAudience(ChannelAudience? audience) => Audience = audience;

    public static Result<StatsReview> Submit(BloggerChannel channel, Guid bloggerUserId, ChannelStats claimed, string? note, DateTimeOffset now)
    {
        if (!channel.IsOwnershipVerified)
        {
            return Result.Failure<StatsReview>(ProfileErrors.StatsNeedOwnership);
        }

        if (claimed.AverageViews is null)
        {
            return Result.Failure<StatsReview>(Error.Validation(
                "stats_review.views_required",
                "Укажите средние просмотры, период и число публикаций — их и подтвердит модератор."));
        }

        var text = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (text is { Length: > NoteMaxLength })
        {
            return Result.Failure<StatsReview>(Error.Validation("stats_review.note_too_long", $"Пояснение — не длиннее {NoteMaxLength} символов."));
        }

        return Result.Success(new StatsReview(channel.Id, channel.ProfileId, bloggerUserId, claimed, text, now));
    }

    /// <summary>Подтвердить. <paramref name="confirmed"/> — цифры, которые модератор увидел на скриншотах.</summary>
    public Result Approve(BloggerChannel channel, ChannelStats confirmed, Guid moderatorId, DateTimeOffset now)
    {
        if (Status != StatsReviewStatus.Pending)
        {
            return Result.Failure(ProfileErrors.StatsReviewNotPending);
        }

        if (channel.Id != ChannelId)
        {
            throw new InvalidOperationException("Заявка относится к другой площадке.");
        }

        channel.ConfirmStatsByScreenshots(confirmed, now);
        if (Audience is { } audience)
        {
            channel.ConfirmAudienceByScreenshots(audience, now);
        }

        Status = StatsReviewStatus.Approved;
        ReviewedAt = now;
        ReviewedBy = moderatorId;
        return Result.Success();
    }

    public Result Reject(string? reason, Guid moderatorId, DateTimeOffset now)
    {
        if (Status != StatsReviewStatus.Pending)
        {
            return Result.Failure(ProfileErrors.StatsReviewNotPending);
        }

        var text = (reason ?? string.Empty).Trim();
        if (text.Length is 0 or > ReasonMaxLength)
        {
            return Result.Failure(Error.Validation("stats_review.reason_required", $"Напишите блогеру, что не так (до {ReasonMaxLength} символов)."));
        }

        Status = StatsReviewStatus.Rejected;
        RejectReason = text;
        ReviewedAt = now;
        ReviewedBy = moderatorId;
        return Result.Success();
    }
}
