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

/// <summary>
/// Заказ глазами участника. <c>bloggerPayout</c> — сколько получит блогер (цена минус комиссия платформы).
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
    DateTime? ClosedAt);
