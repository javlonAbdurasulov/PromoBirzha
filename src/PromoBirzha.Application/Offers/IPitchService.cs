using System.Text.Json.Serialization;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Orders;
using PromoBirzha.Application.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Offers;

[JsonConverter(typeof(CamelCaseEnumConverter<PitchState>))]
public enum PitchState
{
    Open = 1,
    Accepted = 2,
    Declined = 3,

    /// <summary>Никто не ответил вовремя или прошёл день выхода.</summary>
    Expired = 4,
}

/// <summary>
/// Блогер предлагает компании рекламу. <c>requestId</c> — UUID с клиента: повтор вернёт то же предложение.
/// <c>publishOn</c> null — день выберут позже. <c>offerId</c> — ответ ценой на предложение компании: тогда <c>title</c> и
/// <c>text</c> можно не присылать, они берутся из него.
/// </summary>
public sealed record CreatePitchRequest(
    Guid RequestId,
    Guid CompanyProfileId,
    Guid ChannelId,
    AdFormatCode Format,
    string? Title,
    string? Text,
    MoneyDto Price,
    DateOnly? PublishOn = null,
    int? KeepDays = null,
    string? Message = null,
    Guid? OfferId = null);

/// <summary>Свои условия в ответ. <c>round</c> — номер условий, которые человек видит: если они сменились, ответ не принимаем.</summary>
public sealed record CounterPitchRequest(int Round, MoneyDto Price, DateOnly? PublishOn = null, string? Message = null);

public sealed record AcceptPitchRequest(int Round);

public sealed record DeclinePitchRequest(string? Reason = null);

public sealed record PitchTermsResponse(int Round, OfferSide Side, MoneyDto Price, DateOnly? PublishOn, string? Message, DateTime CreatedAt);

/// <summary>
/// Предложение блогера. <c>price</c> и <c>publishOn</c> — последние условия; <c>myTurn</c> — отвечает смотрящий;
/// <c>closedBy</c> — кто отказался; <c>orderId</c> — заказ, если договорились; <c>history</c> — весь торг, старые сверху.
/// <c>dayTaken</c> — день из последних условий уже занят или снят со свободных: согласиться нельзя, нужен другой.
/// Телефоны здесь всегда null: они в заказе.
/// </summary>
public sealed record PitchResponse(
    Guid Id,
    OfferSide ViewerSide,
    PitchState State,
    bool MyTurn,
    int Round,
    string Title,
    string Text,
    Guid ChannelId,
    PlatformCode Platform,
    string Handle,
    AdFormatCode Format,
    MoneyDto Price,
    DateOnly? PublishOn,
    bool DayTaken,
    int? KeepDays,
    DateTime CreatedAt,
    DateTime RespondBy,
    OfferSide? ClosedBy,
    string? DeclineReason,
    Guid? OrderId,
    Guid? OfferId,
    OfferCompanyResponse Company,
    OfferBloggerResponse Blogger,
    IReadOnlyList<PitchTermsResponse> History);

/// <summary>
/// Предложения блогеров компаниям с ценой и торгом (ADR 0040). Согласие — в <see cref="IOrderService"/>: там же, где деньги
/// и места в дне. Чужое предложение — «не найдено».
/// </summary>
public interface IPitchService
{
    Task<Result<PitchResponse>> CreateAsync(Guid bloggerUserId, CreatePitchRequest request, CancellationToken cancellationToken);

    /// <summary>Свои, отправленные или полученные: новые сверху, до 100.</summary>
    Task<IReadOnlyList<PitchResponse>> ListAsync(Guid userId, CancellationToken cancellationToken);

    Task<Result<PitchResponse>> GetAsync(Guid userId, Guid pitchId, CancellationToken cancellationToken);

    Task<Result<PitchResponse>> CounterAsync(Guid userId, Guid pitchId, CounterPitchRequest request, CancellationToken cancellationToken);

    Task<Result<PitchResponse>> DeclineAsync(Guid userId, Guid pitchId, DeclinePitchRequest request, CancellationToken cancellationToken);
}
