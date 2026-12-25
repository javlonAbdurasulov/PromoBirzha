using System.Text.Json.Serialization;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Orders;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Application.Reviews;

namespace PromoBirzha.Application.Tasks;

[JsonConverter(typeof(CamelCaseEnumConverter<AdTaskState>))]
public enum AdTaskState
{
    Open = 1,

    /// <summary>Выбрано столько блогеров, сколько нужно.</summary>
    Filled = 2,

    /// <summary>Компания закрыла задание сама.</summary>
    Closed = 3,

    /// <summary>Последний день выхода рекламы прошёл.</summary>
    Expired = 4,
}

[JsonConverter(typeof(CamelCaseEnumConverter<TaskReplyState>))]
public enum TaskReplyState
{
    Sent = 1,
    Chosen = 2,
    Declined = 3,
    Withdrawn = 4,
}

/// <summary>
/// Новое задание. <c>budget</c> — на всех блогеров вместе, null — цену назовут блогеры; <c>publishBy</c> — последний день выхода рекламы, до него же
/// принимаются отклики; <c>keepDays</c> — сколько не удалять публикацию (null — без условия).
/// <c>requestId</c> — случайный UUID с клиента: повтор запроса вернёт то же задание.
/// </summary>
public sealed record CreateAdTaskRequest(
    Guid RequestId,
    string Title,
    string Brief,
    TopicCode Topic,
    PlatformCode Platform,
    AdFormatCode Format,
    int BloggersNeeded,
    MoneyDto? Budget,
    DateOnly PublishBy,
    int? KeepDays = null);

/// <summary>Отклик: площадка блогера, цена за размещение, день из его свободных дат и сообщение по желанию (до 500 символов).</summary>
public sealed record SaveTaskReplyRequest(Guid ChannelId, MoneyDto Price, DateOnly PublishOn, string? Message = null);

/// <summary>Кто дал задание: по этому блогер решает, откликаться ли. Подробнее — страница компании.</summary>
public sealed record AdTaskCompanyResponse(Guid ProfileId, string Name, string Industry, string? City, string? LogoUrl, TrustResponse Trust);

/// <summary>
/// Задание. <c>replies</c> — сколько откликов не забрали; <c>waiting</c> — сколько ждут решения (только владельцу, блогеру — null);
/// <c>bloggersChosen</c> — выбранные с действующим заказом; <c>myReply</c> — отклик смотрящего блогера.
/// </summary>
public sealed record AdTaskResponse(
    Guid Id,
    AdTaskState State,
    string Title,
    string Brief,
    TopicCode Topic,
    PlatformCode Platform,
    AdFormatCode Format,
    int BloggersNeeded,
    int BloggersChosen,
    MoneyDto? Budget,
    int? KeepDays,
    DateOnly PublishBy,
    DateTime CreatedAt,
    DateTime? ClosedAt,
    int Replies,
    int? Waiting,
    AdTaskCompanyResponse Company,
    TaskReplyResponse? MyReply = null);

/// <summary>
/// Отклик. <c>orderId</c> — заказ, если блогера выбрали; <c>orderState</c> — что сейчас с этим заказом.
/// <c>blogger</c> — кто откликнулся, видит только компания.
/// </summary>
public sealed record TaskReplyResponse(
    Guid Id,
    TaskReplyState State,
    Guid ChannelId,
    string Handle,
    MoneyDto Price,
    DateOnly PublishOn,
    string? Message,
    DateTime CreatedAt,
    Guid? OrderId,
    OrderState? OrderState,
    TaskReplyBloggerResponse? Blogger = null);

/// <summary>Блогер в отклике. <c>stats</c> — null, если площадку уже убрали из профиля.</summary>
public sealed record TaskReplyBloggerResponse(
    Guid ProfileId,
    string Niche,
    string? City,
    string? AvatarUrl,
    string ChannelUrl,
    ChannelStatsResponse? Stats,
    TrustResponse Trust);

/// <summary>Лента заданий. <c>repliesLeftToday</c> — сколько новых откликов блогер ещё может отправить сегодня.</summary>
public sealed record AdTasksPageResponse(IReadOnlyList<AdTaskResponse> Items, int Total, int Page, int PageSize, int RepliesLeftToday);
