using PromoBirzha.Domain.Abstractions;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Orders;

/// <summary>Хранится строкой — не переименовывать.</summary>
public enum OrderAddonStatus
{
    Offered = 1,

    /// <summary>Вторая сторона согласилась, деньги добавлены в эскроу заказа.</summary>
    Accepted = 2,

    Declined = 3,

    /// <summary>Забрал тот, кто предложил.</summary>
    Withdrawn = 4,
}

/// <summary>
/// Доп к заказу (ADR 0044): «что + сумма». Предлагает любая сторона, соглашается другая. Принятый доп увеличивает цену
/// заказа, поэтому выплата, возврат и спор считают его вместе с заказом. Прайс и другие заказы не меняются.
/// </summary>
public sealed class OrderAddon : Entity
{
    public const int TextMinLength = 3;
    public const int TextMaxLength = 200;

    /// <summary>Сколько допов заказа могут ждать ответа одновременно.</summary>
    public const int MaxOpen = 5;

    /// <summary>Сколько всего допов можно предложить в одном заказе.</summary>
    public const int MaxTotal = 30;

    private OrderAddon()
    {
    }

    private OrderAddon(Guid orderId, Guid requestId, OrderSide side, string text, long amountMinor, DateTimeOffset now)
    {
        OrderId = orderId;
        RequestId = requestId;
        Side = side;
        Text = text;
        AmountMinor = amountMinor;
        Status = OrderAddonStatus.Offered;
        CreatedAt = now;
    }

    public Guid OrderId { get; private set; }

    public Guid RequestId { get; private set; }

    /// <summary>Кто предложил.</summary>
    public OrderSide Side { get; private set; }

    public string Text { get; private set; } = string.Empty;

    /// <summary>Сумма в валюте заказа. Вся идёт через сайт: наличных в допах нет.</summary>
    public long AmountMinor { get; private set; }

    public OrderAddonStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? AnsweredAt { get; private set; }

    public uint Version { get; private set; }

    public static OrderAddon Offer(Guid orderId, Guid requestId, OrderSide side, string text, long amountMinor, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amountMinor);
        return new OrderAddon(orderId, requestId, side, text, amountMinor, now);
    }

    public Result Accept(OrderSide side, DateTimeOffset now) => Answer(side, OrderAddonStatus.Accepted, now);

    public Result Decline(OrderSide side, DateTimeOffset now) => Answer(side, OrderAddonStatus.Declined, now);

    public Result Withdraw(OrderSide side, DateTimeOffset now) =>
        side == Side ? Move(OrderAddonStatus.Withdrawn, now) : Result.Failure(OrderAddonErrors.NotYours);

    private Result Answer(OrderSide side, OrderAddonStatus status, DateTimeOffset now) =>
        side == Side ? Result.Failure(OrderAddonErrors.OwnOffer) : Move(status, now);

    private Result Move(OrderAddonStatus status, DateTimeOffset now)
    {
        if (Status != OrderAddonStatus.Offered)
        {
            return Result.Failure(OrderAddonErrors.AlreadyAnswered);
        }

        Status = status;
        AnsweredAt = now;
        return Result.Success();
    }
}

/// <summary>Коды ошибок допов. Фронт показывает текст по коду — коды не переименовываем.</summary>
public static class OrderAddonErrors
{
    public static readonly Error NotFound = Error.NotFound("addon.not_found", "Доп не найден.");

    public static readonly Error WrongOrderStatus = Error.Conflict(
        "addon.wrong_order_status", "Допы можно предлагать и принимать, пока заказ в работе: после оплаты и до ссылки на пост.");

    public static readonly Error AlreadyAnswered =
        Error.Conflict("addon.already_answered", "На этот доп уже ответили или его забрали — на странице показано, что с ним сейчас.");

    public static readonly Error OwnOffer = Error.Conflict("addon.own_offer", "Этот доп предложили вы — ответить должна другая сторона.");

    public static readonly Error NotYours = Error.Conflict("addon.not_yours", "Забрать доп может только тот, кто его предложил.");

    public static readonly Error TooManyOpen =
        Error.Conflict("addon.too_many_open", $"Ответа уже ждут {OrderAddon.MaxOpen} допов. Дождитесь ответа или заберите лишние.");

    public static readonly Error TooMany =
        Error.Conflict("addon.too_many", $"В одном заказе не больше {OrderAddon.MaxTotal} допов. Обсудите остальное новым заказом.");

    public static readonly Error CustomerHasNoMoney = Error.Conflict(
        "addon.customer_has_no_money", "У заказчика сейчас не хватает денег на балансе. Напишите ему в переписке — доп подождёт вашего ответа.");
}
