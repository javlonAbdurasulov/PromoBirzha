using System.Text.Json.Serialization;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Profiles;

namespace PromoBirzha.Application.Orders;

[JsonConverter(typeof(CamelCaseEnumConverter<OrderState>))]
public enum OrderState
{
    AwaitingBlogger = 1,
    Accepted = 2,
    Published = 3,
    Completed = 4,
    Declined = 5,
    Cancelled = 6,
    Expired = 7,
    Disputed = 8,
    Refunded = 9,

    /// <summary>Блогер принял заявку, компания ещё не оплатила (не хватило денег на балансе). Срок — <c>payBy</c>.</summary>
    AwaitingPayment = 10,
}

[JsonConverter(typeof(CamelCaseEnumConverter<OrderSideCode>))]
public enum OrderSideCode
{
    Company = 1,
    Blogger = 2,
    Staff = 3,
}

[JsonConverter(typeof(CamelCaseEnumConverter<DisputeDecision>))]
public enum DisputeDecision
{
    /// <summary>Пост соответствует задаче — деньги блогеру (минус комиссия).</summary>
    Blogger = 1,

    /// <summary>Пост не соответствует или удалён раньше срока — деньги компании.</summary>
    Company = 2,
}

/// <summary>
/// Заказ размещения. Цена берётся из прайса блогера на выбранный формат — клиент её не присылает.
/// <c>requestId</c> — случайный UUID с клиента: повтор запроса (двойной клик, обрыв связи) вернёт тот же заказ,
/// а не спишет деньги второй раз.
/// </summary>
/// <summary>
/// Заявка блогеру (ADR 0022). Деньги не списываются: они замораживаются, когда блогер примет заявку.
/// <c>topic</c> — что рекламируете, коротко (по ней блогер решает, подходит ли ему); <c>brief</c> — подробная задача.
/// </summary>
public sealed record CreateOrderRequest(Guid RequestId, Guid ChannelId, AdFormatCode Format, DateOnly PublishOn, string Brief, string? Topic = null);

/// <summary>
/// Доп к заказу (ADR 0044): что ещё сделать и за сколько. <c>requestId</c> — UUID с клиента: повтор не создаст второй доп.
/// </summary>
public sealed record OfferAddonRequest(Guid RequestId, string? Text, MoneyDto? Price);

/// <summary>offered — ждёт ответа; lapsed — заказ ушёл дальше, а ответа не было.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<OrderAddonState>))]
public enum OrderAddonState
{
    Offered = 1,
    Accepted = 2,
    Declined = 3,
    Withdrawn = 4,
    Lapsed = 5,
}

/// <summary><c>side</c> — кто предложил: отвечает другая сторона.</summary>
public sealed record OrderAddonResponse(
    Guid Id, Offers.OfferSide Side, string Text, MoneyDto Price, OrderAddonState State, DateTime CreatedAt, DateTime? AnsweredAt);

public sealed record DeclineOrderRequest(string Reason);

public sealed record CancelOrderRequest(string? Reason);

public sealed record PublishOrderRequest(string Url);

/// <summary>Компания не согласна с постом: что не так. Пока спор открыт, автоплатёж блогеру остановлен.</summary>
public sealed record OpenDisputeRequest(string Reason);

/// <summary>Решение модератора с комментарием — его видят обе стороны.</summary>
public sealed record ResolveDisputeRequest(DisputeDecision Decision, string Comment);

/// <summary>
/// Сообщение: текст до 2000 символов и/или до 5 проверенных файлов (<c>purpose = chatAttachment</c>).
/// <c>clientId</c> — случайный UUID с клиента: повтор отправки после обрыва связи не создаёт дубль.
/// </summary>
public sealed record SendMessageRequest(Guid ClientId, string? Text, IReadOnlyList<Guid>? FileIds = null);

public sealed record MessageResponse(
    Guid Id,
    Guid OrderId,
    OrderSideCode Side,
    string Text,
    DateTime CreatedAt,
    IReadOnlyList<Files.AttachmentResponse> Attachments);

/// <summary>Сообщения по возрастанию времени. <c>hasMore</c> — есть более старые (запросить с before = id первого).</summary>
public sealed record MessagesPageResponse(IReadOnlyList<MessageResponse> Items, bool HasMore);

/// <summary>
/// Заказ глазами участника. <c>price</c> — полная цена размещения вместе с принятыми допами (<c>addons</c>, по порядку). Если блогер берёт часть наличными (ADR 0021):
/// <c>cashPart</c> — сколько компания отдаёт ему сама, вне платформы (без гарантии платформы); иначе null.
/// <c>onlinePart</c> — сколько идёт через сайт: заморожено в эскроу, возвращается и выплачивается только оно.
/// <c>platformFee</c> — сбор платформы, списывается с баланса блогера. <c>bloggerPayout</c> — сколько в итоге
/// останется на балансе блогера (часть через сайт минус сбор).
/// <c>topic</c> — тематика заявки; <c>companyPhone</c> — телефон заказчика (видят блогер и сотрудники);
/// <c>paymentDue</c> — деньги ещё не заморожены; <c>payBy</c> — до какого момента компании оплатить принятую заявку.
/// <c>customerIsBlogger</c> — заказчик блогер (тогда <c>companyProfileId</c> — его профиль блогера);
/// <c>viewerSide</c> — кем смотрящий приходится заказу: <c>company</c> (заказчик), <c>blogger</c> (исполнитель) или <c>staff</c>.
/// <c>channelId</c> — площадка блогера: по ней «Повторить заказ» находит её в профиле, даже если @имя сменилось.
/// <c>taskId</c> — задание, из которого появился заказ (цену назвал блогер в отклике); null — обычная заявка.
/// <c>respondBy</c> — до какого момента блогер должен ответить; <c>autoCompleteAt</c> — когда деньги уйдут блогеру,
/// если компания не подтвердит пост раньше.
/// </summary>
public sealed record OrderResponse(
    Guid Id,
    OrderState Status,
    Guid CompanyProfileId,
    string CompanyName,
    Guid BloggerProfileId,
    string BloggerName,
    PlatformCode Platform,
    string Handle,
    string ChannelUrl,
    AdFormatCode Format,
    MoneyDto Price,
    MoneyDto BloggerPayout,
    int? PinHours,
    int? KeepDays,
    DateOnly PublishOn,
    string Brief,
    string? PublicationUrl,
    string? CloseReason,
    DateTime CreatedAt,
    DateTime RespondBy,
    DateTime? AcceptedAt,
    DateTime? PublishedAt,
    DateTime? AutoCompleteAt,
    DateTime? ClosedAt,
    string? DisputeReason,
    string? Resolution,
    int UnreadMessages,
    bool CanReview,
    bool ReviewedByMe,
    string? CompanyLogoUrl = null,
    MoneyDto? CashPart = null,
    MoneyDto? OnlinePart = null,
    MoneyDto? PlatformFee = null,
    string? Topic = null,
    string? CompanyPhone = null,
    DateTime? PayBy = null,
    bool PaymentDue = false,
    bool CustomerIsBlogger = false,
    OrderSideCode? ViewerSide = null,
    Guid? TaskId = null,
    Guid? ChannelId = null,
    Guid? PitchId = null,
    IReadOnlyList<OrderAddonResponse>? Addons = null);
