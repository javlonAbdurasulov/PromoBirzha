using PromoBirzha.Domain.Abstractions;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Tasks;

/// <summary>Состояние отклика. Хранится строкой — не переименовывать.</summary>
public enum TaskReplyStatus
{
    /// <summary>Ждёт решения компании.</summary>
    Sent = 1,

    /// <summary>Компания выбрала блогера: есть заказ.</summary>
    Chosen = 2,

    /// <summary>Компания отклонила или выбрала других.</summary>
    Declined = 3,

    /// <summary>Блогер забрал отклик.</summary>
    Withdrawn = 4,
}

/// <summary>
/// Отклик блогера на задание: своя цена, день выхода и короткое сообщение. Один на задание от профиля;
/// пока компания не решила, его можно изменить или забрать. Цены других блогеров откликнувшийся не видит.
/// </summary>
public sealed class TaskReply : Entity
{
    public const int MessageMaxLength = 500;

    private TaskReply()
    {
    }

    private TaskReply(Guid taskId, Guid bloggerUserId, Guid bloggerProfileId, TaskReplyTerms terms, DateTimeOffset now)
    {
        TaskId = taskId;
        BloggerUserId = bloggerUserId;
        BloggerProfileId = bloggerProfileId;
        CreatedAt = now;
        Status = TaskReplyStatus.Sent;
        Apply(terms, now);
    }

    public Guid TaskId { get; private set; }

    public Guid BloggerUserId { get; private set; }

    public Guid BloggerProfileId { get; private set; }

    public Guid ChannelId { get; private set; }

    /// <summary>Аккаунт на момент отклика: площадку блогер может потом убрать из профиля.</summary>
    public string Handle { get; private set; } = string.Empty;

    /// <summary>Цена блогера за это размещение. Вся — через сайт, без наличной части.</summary>
    public long PriceMinor { get; private set; }

    public DateOnly PublishOn { get; private set; }

    public string? Message { get; private set; }

    public TaskReplyStatus Status { get; private set; }

    public Guid? OrderId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public uint Version { get; private set; }

    public static TaskReply Send(Guid taskId, Guid bloggerUserId, Guid bloggerProfileId, TaskReplyTerms terms, DateTimeOffset now) =>
        new(taskId, bloggerUserId, bloggerProfileId, terms, now);

    /// <summary>Новые условия до решения компании; забранный отклик так отправляется снова.</summary>
    public Result Change(TaskReplyTerms terms, DateTimeOffset now)
    {
        if (Status is not (TaskReplyStatus.Sent or TaskReplyStatus.Withdrawn))
        {
            return Result.Failure(AdTaskErrors.ReplyDecided);
        }

        Status = TaskReplyStatus.Sent;
        Apply(terms, now);
        return Result.Success();
    }

    public Result Withdraw(DateTimeOffset now) => Move(TaskReplyStatus.Withdrawn, now);

    public Result Decline(DateTimeOffset now) => Move(TaskReplyStatus.Declined, now);

    public Result Choose(Guid orderId, DateTimeOffset now)
    {
        var moved = Move(TaskReplyStatus.Chosen, now);
        if (moved.IsSuccess)
        {
            OrderId = orderId;
        }

        return moved;
    }

    private Result Move(TaskReplyStatus next, DateTimeOffset now)
    {
        if (Status != TaskReplyStatus.Sent)
        {
            return Result.Failure(AdTaskErrors.ReplyDecided);
        }

        Status = next;
        UpdatedAt = now;
        return Result.Success();
    }

    private void Apply(TaskReplyTerms terms, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(terms.PriceMinor);
        ChannelId = terms.ChannelId;
        Handle = terms.Handle;
        PriceMinor = terms.PriceMinor;
        PublishOn = terms.PublishOn;
        Message = terms.Message;
        UpdatedAt = now;
    }
}

public sealed record TaskReplyTerms(Guid ChannelId, string Handle, long PriceMinor, DateOnly PublishOn, string? Message);
