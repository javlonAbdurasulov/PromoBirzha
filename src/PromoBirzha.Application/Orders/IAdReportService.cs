using System.Text.Json.Serialization;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Files;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Orders;

/// <summary>day — просмотры через 24 часа, week — через 7 дней после выхода.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<AdReportPeriodCode>))]
public enum AdReportPeriodCode
{
    Day = 1,
    Week = 2,
}

/// <summary>upcoming — срок ещё не прошёл; open — ждём цифру; submitted — прислана; missed — блогер не прислал.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<AdReportState>))]
public enum AdReportState
{
    Upcoming = 1,
    Open = 2,
    Submitted = 3,
    Missed = 4,
}

/// <summary>Просмотры со счётчика поста и до 3 скриншотов (<c>purpose = reportProof</c>). При исправлении — весь список заново.</summary>
public sealed record SubmitAdReportRequest(int Views, IReadOnlyList<Guid>? FileIds = null);

/// <summary>
/// Одна цифра отчёта. <c>opensAt</c>–<c>closesAt</c> — когда её можно прислать; <c>canSubmit</c> — смотрит блогер и сейчас
/// может прислать или исправить. <c>correctedAt</c> — цифру исправляли после отправки.
/// </summary>
public sealed record AdReportPeriodResponse(
    AdReportPeriodCode Period,
    AdReportState State,
    DateTime OpensAt,
    DateTime ClosesAt,
    int? Views,
    DateTime? SubmittedAt,
    DateTime? CorrectedAt,
    bool CanSubmit,
    IReadOnlyList<AttachmentResponse> Screenshots);

/// <summary>Отчёт по рекламе заказа: у сторис одна цифра, у остальных две. Цифры называет блогер, платформа их не проверяет.</summary>
public sealed record AdReportResponse(Guid OrderId, IReadOnlyList<AdReportPeriodResponse> Periods);

public interface IAdReportService
{
    Task<Result<AdReportResponse>> GetAsync(Guid userId, bool isStaff, Guid orderId, CancellationToken cancellationToken);

    Task<Result<AdReportResponse>> SubmitAsync(Guid bloggerUserId, Guid orderId, string period, SubmitAdReportRequest request, CancellationToken cancellationToken);

    /// <summary>Напомнить блогерам, у которых подошёл срок. По одному разу на каждую цифру.</summary>
    Task<int> RemindAsync(CancellationToken cancellationToken);
}
