using PromoBirzha.Domain.Abstractions;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Tasks;

/// <summary>Состояние задания. Хранится строкой — не переименовывать. «Срок вышел» не хранится: видно по <see cref="AdTask.PublishBy"/>.</summary>
public enum AdTaskStatus
{
    /// <summary>Блогеры видят задание в ленте и откликаются.</summary>
    Open = 1,

    /// <summary>Выбрано столько блогеров, сколько нужно.</summary>
    Filled = 2,

    /// <summary>Компания закрыла задание сама.</summary>
    Closed = 3,
}

/// <summary>
/// Задание (ADR 0036): компания описывает рекламу и бюджет, блогеры откликаются своей ценой и днём, компания выбирает.
/// Денег в самом задании нет: бюджет — ориентир, деньги замораживаются по заказу каждого выбранного блогера.
/// </summary>
public sealed class AdTask : Entity
{
    public const int TitleMinLength = 5;
    public const int TitleMaxLength = 120;
    public const int BriefMinLength = 20;
    public const int BriefMaxLength = 2000;
    public const int MaxBloggers = 20;
    public const int MaxKeepDays = 365;

    /// <summary>На сколько дней вперёд можно назначить срок.</summary>
    public const int HorizonDays = 90;

    /// <summary>Сколько заданий компания держит открытыми одновременно: лента не для рассылки одинаковых объявлений.</summary>
    public const int MaxOpenPerCompany = 10;

    private AdTask()
    {
    }

    private AdTask(AdTaskDraft draft, DateTimeOffset now)
    {
        RequestId = draft.RequestId;
        CompanyUserId = draft.CompanyUserId;
        CompanyProfileId = draft.CompanyProfileId;
        Title = draft.Title;
        Brief = draft.Brief;
        Topic = draft.Topic;
        Platform = draft.Platform;
        Format = draft.Format;
        BloggersNeeded = draft.BloggersNeeded;
        BudgetMinor = draft.Budget?.MinorUnits;
        Currency = draft.Currency.Code;
        KeepDays = draft.KeepDays;
        PublishBy = draft.PublishBy;
        Status = AdTaskStatus.Open;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid RequestId { get; private set; }

    public Guid CompanyUserId { get; private set; }

    public Guid CompanyProfileId { get; private set; }

    /// <summary>Что рекламируют, коротко. Уходит в заказ как тематика заявки.</summary>
    public string Title { get; private set; } = string.Empty;

    public string Brief { get; private set; } = string.Empty;

    public BloggerTopic Topic { get; private set; }

    public Platform Platform { get; private set; }

    public AdFormat Format { get; private set; }

    public int BloggersNeeded { get; private set; }

    /// <summary>Бюджет на всех блогеров вместе. Ориентир: сумму выбранных откликов он не ограничивает. null — компания ждёт цен от блогеров (ADR 0041).</summary>
    public long? BudgetMinor { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>Сколько дней не удалять публикацию; null — без условия.</summary>
    public int? KeepDays { get; private set; }

    /// <summary>Последний день, когда реклама может выйти. До него же принимаются отклики.</summary>
    public DateOnly PublishBy { get; private set; }

    public AdTaskStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public uint Version { get; private set; }

    public Money? Budget => BudgetMinor is { } minor ? Money.Create(minor, SharedKernel.Currency.FromCode(Currency).Value) : null;

    public static AdTask Create(AdTaskDraft draft, DateTimeOffset now)
    {
        if (draft.Budget is { } budget)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(budget.MinorUnits);
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(draft.BloggersNeeded, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(draft.BloggersNeeded, MaxBloggers);
        return new AdTask(draft, now);
    }

    public bool AcceptsReplies(DateOnly today) => Status == AdTaskStatus.Open && today <= PublishBy;

    /// <summary>
    /// Выбран ещё один блогер; <paramref name="active"/> — сколько выбранных с действующим заказом вместе с ним.
    /// Версия меняется всегда: два одновременных выбора на последнее место не пройдут оба.
    /// </summary>
    public Result NoteChosen(int active, DateOnly today, DateTimeOffset now)
    {
        if (!AcceptsReplies(today) || active > BloggersNeeded)
        {
            return Result.Failure(AdTaskErrors.NotOpen);
        }

        UpdatedAt = now;
        if (active == BloggersNeeded)
        {
            Status = AdTaskStatus.Filled;
            ClosedAt = now;
        }

        return Result.Success();
    }

    public Result Close(DateTimeOffset now)
    {
        if (Status != AdTaskStatus.Open)
        {
            return Result.Failure(AdTaskErrors.NotOpen);
        }

        Status = AdTaskStatus.Closed;
        ClosedAt = now;
        UpdatedAt = now;
        return Result.Success();
    }
}

/// <summary>Проверенные сервисом данные нового задания.</summary>
public sealed record AdTaskDraft(
    Guid RequestId,
    Guid CompanyUserId,
    Guid CompanyProfileId,
    string Title,
    string Brief,
    BloggerTopic Topic,
    Platform Platform,
    AdFormat Format,
    int BloggersNeeded,
    Money? Budget,
    Currency Currency,
    int? KeepDays,
    DateOnly PublishBy);
