using PromoBirzha.Domain.Abstractions;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Orders;

/// <summary>Статусы заказа. Хранятся строкой — не переименовывать.</summary>
public enum OrderStatus
{
    /// <summary>Оплачен, деньги в эскроу, ждём ответа блогера.</summary>
    AwaitingBlogger = 1,

    /// <summary>Блогер согласился, день занят.</summary>
    Accepted = 2,

    /// <summary>Блогер прислал ссылку на пост, ждём подтверждения компании.</summary>
    Published = 3,

    /// <summary>Деньги ушли блогеру.</summary>
    Completed = 4,

    /// <summary>Блогер отказался — деньги вернулись компании.</summary>
    Declined = 5,

    /// <summary>Компания отменила — деньги вернулись компании.</summary>
    Cancelled = 6,

    /// <summary>Блогер не ответил вовремя — деньги вернулись компании.</summary>
    Expired = 7,

    /// <summary>Компания оспорила пост: деньги заморожены до решения модератора, автоплатёж остановлен.</summary>
    Disputed = 8,

    /// <summary>Спор решён в пользу компании — деньги вернулись ей.</summary>
    Refunded = 9,
}

/// <summary>
/// Заказ на одно размещение. Цена и условия копируются из прайса в момент заказа: если блогер потом
/// поменяет цены, заказ остаётся на тех условиях, за которые заплатили.
/// Переходы — только методами ниже; деньги двигает сервис в той же транзакции базы.
/// Если блогер берёт часть цены наличными (ADR 0021), через платформу и эскроу идёт только <see cref="OnlineMinor"/>;
/// наличные стороны передают сами, платформа их не гарантирует и в спорах не распределяет.
/// </summary>
public sealed class Order : Entity
{
    public const int BriefMinLength = 10;
    public const int BriefMaxLength = 2000;
    public const int ReasonMaxLength = 300;
    public const int UrlMaxLength = 300;

    private Order()
    {
    }

    private Order(OrderDraft draft, DateTimeOffset now, DateTimeOffset respondBy)
    {
        RequestId = draft.RequestId;
        CompanyUserId = draft.CompanyUserId;
        CompanyProfileId = draft.CompanyProfileId;
        CompanyName = draft.CompanyName;
        BloggerUserId = draft.BloggerUserId;
        BloggerProfileId = draft.BloggerProfileId;
        BloggerName = draft.BloggerName;
        ChannelId = draft.ChannelId;
        Platform = draft.Platform;
        Handle = draft.Handle;
        Format = draft.Format;
        PriceMinor = draft.Price.MinorUnits;
        CashMinor = draft.CashMinor;
        Currency = draft.Price.Currency.Code;
        PinHours = draft.PinHours;
        KeepDays = draft.KeepDays;
        PlatformFeeMinor = draft.PlatformFeeMinor;
        PublishOn = draft.PublishOn;
        Brief = draft.Brief;
        Status = OrderStatus.AwaitingBlogger;
        CreatedAt = now;
        UpdatedAt = now;
        RespondBy = respondBy;
    }

    public Guid RequestId { get; private set; }

    public Guid CompanyUserId { get; private set; }

    public Guid CompanyProfileId { get; private set; }

    public string CompanyName { get; private set; } = string.Empty;

    public Guid BloggerUserId { get; private set; }

    public Guid BloggerProfileId { get; private set; }

    public string BloggerName { get; private set; } = string.Empty;

    public Guid ChannelId { get; private set; }

    public Platform Platform { get; private set; }

    public string Handle { get; private set; } = string.Empty;

    public AdFormat Format { get; private set; }

    /// <summary>Полная цена размещения — вместе с наличной частью.</summary>
    public long PriceMinor { get; private set; }

    /// <summary>Сколько из цены блогер получает наличными от компании, вне платформы. 0 — всё через сайт.</summary>
    public long CashMinor { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    public int? PinHours { get; private set; }

    public int? KeepDays { get; private set; }

    /// <summary>
    /// Процентная комиссия — только у заказов, созданных до ADR 0021. Новые заказы — 0, вместо неё фиксированный сбор.
    /// </summary>
    public int CommissionBasisPoints { get; private set; }

    /// <summary>Фиксированный сбор платформы за размещение на момент заказа; списывается с баланса блогера после выплаты.</summary>
    public long PlatformFeeMinor { get; private set; }

    /// <summary>День выхода поста в часовом поясе блогера.</summary>
    public DateOnly PublishOn { get; private set; }

    public string Brief { get; private set; } = string.Empty;

    public OrderStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>До этого момента блогер должен ответить, иначе деньги вернутся компании.</summary>
    public DateTimeOffset RespondBy { get; private set; }

    public DateTimeOffset? AcceptedAt { get; private set; }

    public DateTimeOffset? PublishedAt { get; private set; }

    public string? PublicationUrl { get; private set; }

    /// <summary>Если компания не подтвердит выход поста, деньги уйдут блогеру в этот момент.</summary>
    public DateTimeOffset? AutoCompleteAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>Причина отказа блогера или отмены компанией.</summary>
    public string? CloseReason { get; private set; }

    public string? DisputeReason { get; private set; }

    public DateTimeOffset? DisputedAt { get; private set; }

    /// <summary>Решение модератора по спору — видят обе стороны.</summary>
    public string? Resolution { get; private set; }

    public Guid? ResolvedBy { get; private set; }

    public uint Version { get; private set; }

    public Money Price => Money.Create(PriceMinor, SharedKernel.Currency.FromCode(Currency).Value);

    /// <summary>Часть цены, которая идёт через платформу: её замораживают в эскроу, возвращают и выплачивают.</summary>
    public long OnlineMinor => PriceMinor - CashMinor;

    /// <summary>Процентная комиссия старых заказов: от части через сайт, округление вниз. У новых заказов — 0.</summary>
    public long CommissionMinor => OnlineMinor * CommissionBasisPoints / 10_000;

    /// <summary>Сколько в итоге останется на балансе блогера: часть через сайт минус сбор (и комиссия старых заказов).</summary>
    public long BloggerPayoutMinor => OnlineMinor - CommissionMinor - PlatformFeeMinor;

    public bool IsOpen => Status is OrderStatus.AwaitingBlogger or OrderStatus.Accepted or OrderStatus.Published or OrderStatus.Disputed;

    public static Order Place(OrderDraft draft, DateTimeOffset now, DateTimeOffset respondBy)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(draft.Price.MinorUnits);
        ArgumentOutOfRangeException.ThrowIfNegative(draft.CashMinor);
        ArgumentOutOfRangeException.ThrowIfNegative(draft.PlatformFeeMinor);

        // Сбор списывается с того, что пришло через сайт: часть через сайт должна его покрывать.
        ArgumentOutOfRangeException.ThrowIfGreaterThan(draft.CashMinor + draft.PlatformFeeMinor, draft.Price.MinorUnits);
        if (draft.CashMinor >= draft.Price.MinorUnits)
        {
            throw new ArgumentOutOfRangeException(nameof(draft), "Наличными нельзя всю цену: часть должна идти через сайт.");
        }
        return new Order(draft, now, respondBy);
    }

    public Result Accept(DateTimeOffset now)
    {
        if (Status != OrderStatus.AwaitingBlogger)
        {
            return Result.Failure(OrderErrors.WrongStatus);
        }

        if (now >= RespondBy)
        {
            return Result.Failure(OrderErrors.ResponseTimeOver);
        }

        Status = OrderStatus.Accepted;
        AcceptedAt = now;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result Decline(string reason, DateTimeOffset now)
    {
        if (Status != OrderStatus.AwaitingBlogger)
        {
            return Result.Failure(OrderErrors.WrongStatus);
        }

        Close(OrderStatus.Declined, reason, now);
        return Result.Success();
    }

    /// <summary>
    /// Компания отменяет, пока блогер не ответил, или если блогер согласился, но день выхода прошёл без поста.
    /// После выхода поста отменить нельзя — только подтвердить (споры — следующая фаза).
    /// </summary>
    public Result Cancel(string? reason, DateOnly bloggerToday, DateTimeOffset now)
    {
        var missedDate = Status == OrderStatus.Accepted && bloggerToday > PublishOn;
        if (Status != OrderStatus.AwaitingBlogger && !missedDate)
        {
            return Result.Failure(Status == OrderStatus.Accepted ? OrderErrors.CancelAfterAccept : OrderErrors.WrongStatus);
        }

        Close(OrderStatus.Cancelled, reason, now);
        return Result.Success();
    }

    public Result Expire(DateTimeOffset now)
    {
        if (Status != OrderStatus.AwaitingBlogger || now < RespondBy)
        {
            return Result.Failure(OrderErrors.WrongStatus);
        }

        Close(OrderStatus.Expired, null, now);
        return Result.Success();
    }

    /// <summary>Ссылку на пост можно прислать с дня выхода: раньше заказчик не ждёт.</summary>
    public Result MarkPublished(string url, DateOnly bloggerToday, TimeSpan confirmWindow, DateTimeOffset now)
    {
        if (Status != OrderStatus.Accepted)
        {
            return Result.Failure(OrderErrors.WrongStatus);
        }

        if (bloggerToday < PublishOn)
        {
            return Result.Failure(OrderErrors.TooEarlyToPublish);
        }

        Status = OrderStatus.Published;
        PublicationUrl = url;
        PublishedAt = now;
        AutoCompleteAt = now + confirmWindow;
        UpdatedAt = now;
        return Result.Success();
    }

    /// <summary>Компания подтвердила выход поста или истекло время на проверку.</summary>
    public Result Complete(DateTimeOffset now, bool automatic)
    {
        if (Status != OrderStatus.Published)
        {
            return Result.Failure(OrderErrors.WrongStatus);
        }

        if (automatic && (AutoCompleteAt is null || now < AutoCompleteAt))
        {
            return Result.Failure(OrderErrors.WrongStatus);
        }

        Status = OrderStatus.Completed;
        ClosedAt = now;
        UpdatedAt = now;
        return Result.Success();
    }

    /// <summary>
    /// Компания не согласна с постом (не по задаче, удалён раньше срока). Можно, пока не истекло время на проверку:
    /// после этого деньги уже ушли блогеру.
    /// </summary>
    public Result OpenDispute(string reason, DateTimeOffset now)
    {
        if (Status != OrderStatus.Published)
        {
            return Result.Failure(OrderErrors.WrongStatus);
        }

        if (AutoCompleteAt is { } deadline && now >= deadline)
        {
            return Result.Failure(OrderErrors.DisputeWindowClosed);
        }

        Status = OrderStatus.Disputed;
        DisputeReason = reason;
        DisputedAt = now;
        AutoCompleteAt = null;
        UpdatedAt = now;
        return Result.Success();
    }

    /// <summary>Модератор решил спор: деньги блогеру (заказ выполнен) или компании (возврат).</summary>
    public Result Resolve(bool inFavourOfBlogger, string comment, Guid staffId, DateTimeOffset now)
    {
        if (Status != OrderStatus.Disputed)
        {
            return Result.Failure(OrderErrors.NotDisputed);
        }

        Status = inFavourOfBlogger ? OrderStatus.Completed : OrderStatus.Refunded;
        Resolution = comment;
        ResolvedBy = staffId;
        ClosedAt = now;
        UpdatedAt = now;
        return Result.Success();
    }

    private void Close(OrderStatus status, string? reason, DateTimeOffset now)
    {
        Status = status;
        CloseReason = reason;
        ClosedAt = now;
        UpdatedAt = now;
    }
}

/// <summary>Всё, что сервис собрал и проверил перед созданием заказа. <c>Price</c> — полная цена вместе с наличной частью.</summary>
public sealed record OrderDraft(
    Guid RequestId,
    Guid CompanyUserId,
    Guid CompanyProfileId,
    string CompanyName,
    Guid BloggerUserId,
    Guid BloggerProfileId,
    string BloggerName,
    Guid ChannelId,
    Platform Platform,
    string Handle,
    AdFormat Format,
    Money Price,
    long CashMinor,
    int? PinHours,
    int? KeepDays,
    long PlatformFeeMinor,
    DateOnly PublishOn,
    string Brief);
