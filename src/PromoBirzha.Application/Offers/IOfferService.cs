using System.Text.Json.Serialization;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Orders;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Application.Reviews;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Offers;

[JsonConverter(typeof(CamelCaseEnumConverter<OfferKindCode>))]
public enum OfferKindCode
{
    Ambassador = 1,
    VideoIntegration = 2,
    Banner = 3,
    Post = 4,
}

/// <summary>expired — блогер не ответил за 14 дней; closed — разговор завершила одна из сторон.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<OfferState>))]
public enum OfferState
{
    Sent = 1,
    Interested = 2,
    Declined = 3,
    Withdrawn = 4,
    Closed = 5,
    Expired = 6,
}

[JsonConverter(typeof(CamelCaseEnumConverter<OfferSide>))]
public enum OfferSide
{
    Company = 1,
    Blogger = 2,
}

/// <summary>Новое предложение. <c>budget</c> — по желанию. <c>requestId</c> — UUID с клиента: повтор вернёт то же предложение.</summary>
public sealed record CreateOfferRequest(Guid RequestId, Guid BloggerProfileId, OfferKindCode Kind, string? Title, string? Text, MoneyDto? Budget = null);

public sealed record DeclineOfferRequest(string? Reason = null);

public sealed record SendOfferMessageRequest(Guid ClientId, string? Text);

/// <summary><c>phone</c> — только блогеру и только после «Интересно», пока разговор не завершён.</summary>
public sealed record OfferCompanyResponse(Guid ProfileId, string Name, string Industry, string? City, string? LogoUrl, string? Phone, TrustResponse Trust);

/// <summary><c>handle</c> — основной аккаунт; <c>phone</c> — только компании после «Интересно»; null и тогда, если блогер телефон не указал.</summary>
public sealed record OfferBloggerResponse(Guid ProfileId, string DisplayName, string? Handle, string Niche, string? AvatarUrl, string? Phone);

/// <summary><c>pitchId</c> — цена, которую блогер назвал в ответ (последняя); <c>unread</c> — новые сообщения другой стороны; <c>isNew</c> — блогер ещё не открывал предложение.</summary>
public sealed record OfferResponse(
    Guid Id,
    OfferSide ViewerSide,
    OfferState State,
    OfferKindCode Kind,
    string Title,
    string Text,
    MoneyDto? Budget,
    DateTime CreatedAt,
    DateTime RespondBy,
    DateTime? AnsweredAt,
    string? DeclineReason,
    OfferCompanyResponse Company,
    OfferBloggerResponse Blogger,
    int Unread,
    bool IsNew,
    Guid? PitchId = null);

public sealed record OfferMessageResponse(Guid Id, OfferSide Side, string Text, DateTime CreatedAt);

/// <summary>Предложения компаний блогерам (ADR 0039). Чужое предложение — «не найдено».</summary>
public interface IOfferService
{
    Task<Result<OfferResponse>> CreateAsync(Guid companyUserId, CreateOfferRequest request, CancellationToken cancellationToken);

    /// <summary>Свои предложения, отправленные или полученные: новые сверху, до 100. Забранные блогеру не видны.</summary>
    Task<IReadOnlyList<OfferResponse>> ListAsync(Guid userId, CancellationToken cancellationToken);

    Task<Result<OfferResponse>> GetAsync(Guid userId, Guid offerId, CancellationToken cancellationToken);

    Task<Result<OfferResponse>> InterestedAsync(Guid bloggerUserId, Guid offerId, CancellationToken cancellationToken);

    Task<Result<OfferResponse>> DeclineAsync(Guid bloggerUserId, Guid offerId, DeclineOfferRequest request, CancellationToken cancellationToken);

    Task<Result<OfferResponse>> WithdrawAsync(Guid companyUserId, Guid offerId, CancellationToken cancellationToken);

    /// <summary>Завершить разговор: больше не переписываемся, телефоны скрыты.</summary>
    Task<Result<OfferResponse>> CloseAsync(Guid userId, Guid offerId, CancellationToken cancellationToken);

    /// <summary>Последние 200 сообщений, старые сверху.</summary>
    Task<Result<IReadOnlyList<OfferMessageResponse>>> MessagesAsync(Guid userId, Guid offerId, CancellationToken cancellationToken);

    Task<Result<OfferMessageResponse>> SendAsync(Guid userId, Guid offerId, SendOfferMessageRequest request, CancellationToken cancellationToken);

    Task<Result> MarkReadAsync(Guid userId, Guid offerId, CancellationToken cancellationToken);
}
