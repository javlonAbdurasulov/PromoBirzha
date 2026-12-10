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
public sealed record CreateOrderRequest(Guid RequestId, Guid ChannelId, AdFormatCode Format, DateOnly PublishOn, string Brief);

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
/// Заказ глазами участника. <c>price</c> — полная цена размещения. Если блогер берёт часть наличными (ADR 0021):
/// <c>cashPart</c> — сколько компания отдаёт ему сама, вне платформы (без гарантии платформы); иначе null.
/// <c>onlinePart</c> — сколько идёт через сайт: заморожено в эскроу, возвращается и выплачивается только оно.
/// <c>platformFee</c> — сбор платформы, списывается с баланса блогера. <c>bloggerPayout</c> — сколько в итоге
/// останется на балансе блогера (часть через сайт минус сбор).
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
    MoneyDto? PlatformFee = null);
