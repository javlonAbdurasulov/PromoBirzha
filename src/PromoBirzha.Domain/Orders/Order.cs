using PromoBirzha.Domain.Abstractions;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Orders;

/// <summary>Статусы заказа. Хранятся строкой — не переименовывать.</summary>
public enum OrderStatus
{
    /// <summary>
    /// Заявка у блогера: ждём ответа. С ADR 0022 деньги на этом шаге не замораживаются (<see cref="Order.PaymentDue"/>);
    /// у заказов до ADR 0022 они уже в эскроу.
    /// </summary>
    AwaitingBlogger = 1,

    /// <summary>Блогер согласился, деньги в эскроу, день занят.</summary>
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

    /// <summary>
    /// Блогер принял заявку, но на балансе компании не хватило денег: у неё есть время пополнить и оплатить (ADR 0022).
    /// День ещё не занят — первая оплаченная заявка на этот день его забирает.
    /// </summary>
    AwaitingPayment = 10,
}

/// <summary>
/// Заказ на одно размещение. Начинается заявкой без денег: блогер видит тематику, задачу и телефон заказчика
/// и решает, браться ли; деньги замораживаются, когда он принял (ADR 0022). Цена и условия копируются из прайса в момент заказа: если блогер потом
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
    public const int TopicMinLength = 3;
    public const int TopicMaxLength = 120;

    /// <summary>Сколько принятых, но не оплаченных заявок может быть у блогера на один день.</summary>
    public const int MaxUnpaidPerDay = 3;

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
        Topic = draft.Topic;
        CompanyPhone = draft.CompanyPhone;
        CustomerIsBlogger = draft.CustomerIsBlogger;
        TaskId = draft.TaskId;
        PitchId = draft.PitchId;
        PaymentDue = true;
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

    /// <summary>Полная цена размещения — вместе с наличной частью и принятыми допами (ADR 0044).</summary>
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

    /// <summary>Что рекламирует компания, коротко: блогер решает по ней, подходит ли ему заявка.</summary>
    public string? Topic { get; private set; }

    /// <summary>Телефон заказчика на момент заявки: виден блогеру.</summary>
    public string? CompanyPhone { get; private set; }

    /// <summary>
    /// Заказчик — блогер, который рекламирует свой канал (ADR 0023). Тогда <see cref="CompanyProfileId"/> — id его профиля
    /// блогера, а <see cref="CompanyName"/> — его @основной аккаунт.
    /// </summary>
    public bool CustomerIsBlogger { get; private set; }

    /// <summary>
    /// Задание, из которого появился заказ (ADR 0036): цену и день назвал блогер в отклике, прайс не участвует.
    /// null — обычная заявка.
    /// </summary>
    public Guid? TaskId { get; private set; }

    /// <summary>Предложение блогера, по которому договорились (ADR 0040): цена и день — из торга. null — другой путь.</summary>
    public Guid? PitchId { get; private set; }

    /// <summary>Цену и день назвали стороны, а не прайс: формата в прайсе может и не быть.</summary>
    public bool HasOwnTerms => TaskId is not null || PitchId is not null;

    /// <summary>
    /// Деньги ещё не заморожены: заявка ждёт ответа или оплаты. Тогда при отказе, отмене и просрочке возвращать нечего.
    /// У заказов до ADR 0022 — false: они оплачивались сразу.
    /// </summary>
    public bool PaymentDue { get; private set; }

    /// <summary>До этого момента компания должна оплатить принятую заявку, иначе она закроется.</summary>
    public DateTimeOffset? PayBy { get; private set; }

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

    public bool IsOpen => Status is OrderStatus.AwaitingBlogger or OrderStatus.AwaitingPayment or OrderStatus.Accepted or OrderStatus.Published or OrderStatus.Disputed;

    /// <summary>Деньги сейчас в эскроу этого заказа.</summary>
    public bool MoneyHeld => !PaymentDue && Status is OrderStatus.AwaitingBlogger or OrderStatus.Accepted or OrderStatus.Published or OrderStatus.Disputed;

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

    /// <summary>Блогер принял, деньги компании заморожены (сервис сделал проводку в той же транзакции): день занят.</summary>
    public Result Accept(DateTimeOffset now)
    {
        var can = CanAccept(now);
        if (can.IsFailure)
        {
            return can;
        }

        Status = OrderStatus.Accepted;
        PaymentDue = false;
        AcceptedAt = now;
        UpdatedAt = now;
        return Result.Success();
    }

    /// <summary>Блогер принял, но у компании не хватило денег: ждём оплаты до <paramref name="payBy"/>.</summary>
    public Result AcceptAwaitingPayment(DateTimeOffset now, DateTimeOffset payBy)
    {
        var can = CanAccept(now);
        if (can.IsFailure)
        {
            return can;
        }

        if (!PaymentDue)
        {
            return Result.Failure(OrderErrors.WrongStatus);
        }

        Status = OrderStatus.AwaitingPayment;
        AcceptedAt = now;
        PayBy = payBy;
        UpdatedAt = now;
        return Result.Success();
    }

    /// <summary>
    /// Стороны согласились на доп (ADR 0044), деньги за него уже в эскроу (проводка — в сервисе). Только пока заказ в работе:
    /// после ссылки на пост заказчик проверяет то, за что заплатил, и сумма больше не меняется.
    /// </summary>
    public Result AddAddon(long amountMinor, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amountMinor);
        if (Status != OrderStatus.Accepted)
        {
            return Result.Failure(OrderAddonErrors.WrongOrderStatus);
        }

        PriceMinor = checked(PriceMinor + amountMinor);
        UpdatedAt = now;
        return Result.Success();
    }

    /// <summary>Компания оплатила принятую заявку (проводка — в сервисе): день занят.</summary>
    public Result Pay(DateTimeOffset now)
    {
        if (Status != OrderStatus.AwaitingPayment)
        {
            return Result.Failure(OrderErrors.WrongStatus);
        }

        if (PayBy is { } deadline && now >= deadline)
        {
            return Result.Failure(OrderErrors.PaymentTimeOver);
        }

        Status = OrderStatus.Accepted;
        PaymentDue = false;
        PayBy = null;
        UpdatedAt = now;
        return Result.Success();
    }

    /// <summary>День заняла другая оплаченная заявка: эта закрывается без денег.</summary>
    public Result CloseDayTaken(DateTimeOffset now)
    {
        if (Status is not (OrderStatus.AwaitingBlogger or OrderStatus.AwaitingPayment) || !PaymentDue)
        {
            return Result.Failure(OrderErrors.WrongStatus);
        }

        Close(OrderStatus.Declined, DayTakenReason, now);
        return Result.Success();
    }

    public const string DayTakenReason = "Этот день у блогера занял другой заказ. Выберите другой день.";

    private Result CanAccept(DateTimeOffset now)
    {
        if (Status != OrderStatus.AwaitingBlogger)
        {
            return Result.Failure(OrderErrors.WrongStatus);
        }

        return now >= RespondBy ? Result.Failure(OrderErrors.ResponseTimeOver) : Result.Success();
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
    /// Компания отменяет, пока блогер не ответил или пока принятая заявка не оплачена, или если блогер согласился,
    /// но день выхода прошёл без поста. После выхода поста отменить нельзя — только подтвердить или оспорить.
    /// </summary>
    public Result Cancel(string? reason, DateOnly bloggerToday, DateTimeOffset now)
    {
        var missedDate = Status == OrderStatus.Accepted && bloggerToday > PublishOn;
        if (Status is not (OrderStatus.AwaitingBlogger or OrderStatus.AwaitingPayment) && !missedDate)
        {
            return Result.Failure(Status == OrderStatus.Accepted ? OrderErrors.CancelAfterAccept : OrderErrors.WrongStatus);
        }

        Close(OrderStatus.Cancelled, reason, now);
        return Result.Success();
    }

    /// <summary>Блогер не ответил вовремя или компания не оплатила принятую заявку вовремя.</summary>
    public Result Expire(DateTimeOffset now)
    {
        var silent = Status == OrderStatus.AwaitingBlogger && now >= RespondBy;
        var unpaid = Status == OrderStatus.AwaitingPayment && PayBy is { } deadline && now >= deadline;
        if (!silent && !unpaid)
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
    string Brief,
    string? Topic = null,
    string? CompanyPhone = null,
    bool CustomerIsBlogger = false,
    Guid? TaskId = null,
    Guid? PitchId = null);
