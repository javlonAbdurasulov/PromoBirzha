using PromoBirzha.Domain.Abstractions;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Orders;

/// <summary>За какой срок просмотры. Хранится строкой — не переименовывать.</summary>
public enum AdReportPeriod
{
    /// <summary>Через 24 часа после выхода.</summary>
    Day = 1,

    /// <summary>Через 7 дней после выхода.</summary>
    Week = 2,
}

/// <summary>
/// Отчёт по рекламе (ADR 0038): сколько просмотров набрал пост за срок. Цифру называет блогер, скриншот — по желанию;
/// платформа её не проверяет и с выплатой не связывает. Строка появляется, когда блогеру напомнили или когда он прислал цифры.
/// Время считаем от момента, когда блогер прислал ссылку на пост.
/// </summary>
public sealed class AdReport : Entity
{
    public const int MaxViews = 1_000_000_000;
    public const int MaxScreenshots = 3;

    /// <summary>Сколько после отправки можно исправить опечатку.</summary>
    public static readonly TimeSpan CorrectionWindow = TimeSpan.FromHours(24);

    /// <summary>Напоминаем в первые дни срока: старым заказам, о которых уже поздно просить, не пишем.</summary>
    public static readonly TimeSpan ReminderWindow = TimeSpan.FromDays(2);

    private AdReport()
    {
    }

    public AdReport(Guid orderId, AdReportPeriod period)
    {
        OrderId = orderId;
        Period = period;
    }

    public Guid OrderId { get; private set; }

    public AdReportPeriod Period { get; private set; }

    public int? Views { get; private set; }

    public DateTimeOffset? RemindedAt { get; private set; }

    public DateTimeOffset? SubmittedAt { get; private set; }

    /// <summary>Когда цифру исправили после отправки; заказчик это видит.</summary>
    public DateTimeOffset? CorrectedAt { get; private set; }

    /// <summary>Сторис исчезает через сутки — за неделю о ней отчитываться нечем.</summary>
    public static IReadOnlyList<AdReportPeriod> PeriodsOf(AdFormat format) =>
        format == AdFormat.Story ? [AdReportPeriod.Day] : [AdReportPeriod.Day, AdReportPeriod.Week];

    public static TimeSpan OpensAfter(AdReportPeriod period) => period == AdReportPeriod.Day ? TimeSpan.FromHours(24) : TimeSpan.FromDays(7);

    /// <summary>
    /// Счётчик у поста один и всё время растёт: если принять «за 24 часа» через неделю, под этой подписью окажутся
    /// просмотры за неделю. Поэтому у каждого срока есть конец.
    /// </summary>
    public static TimeSpan ClosesAfter(AdReportPeriod period) => TimeSpan.FromDays(period == AdReportPeriod.Day ? 3 : 14);

    public bool CanCorrect(DateTimeOffset now) => SubmittedAt is { } at && now < at + CorrectionWindow;

    public void MarkReminded(DateTimeOffset now) => RemindedAt = now;

    /// <summary>Прислать цифру или исправить её в течение суток.</summary>
    public Result Submit(int views, DateTimeOffset publishedAt, DateTimeOffset now)
    {
        if (SubmittedAt is not null)
        {
            if (!CanCorrect(now))
            {
                return Result.Failure(AdReportErrors.CorrectionOver);
            }

            Views = views;
            CorrectedAt = now;
            return Result.Success();
        }

        if (now < publishedAt + OpensAfter(Period))
        {
            return Result.Failure(AdReportErrors.TooEarly);
        }

        if (now >= publishedAt + ClosesAfter(Period))
        {
            return Result.Failure(AdReportErrors.TooLate);
        }

        Views = views;
        SubmittedAt = now;
        return Result.Success();
    }
}

public static class AdReportErrors
{
    public static readonly Error TooEarly = Error.Conflict("report.too_early", "Срок ещё не прошёл: цифры можно прислать позже.");

    public static readonly Error TooLate = Error.Conflict("report.too_late", "Время для этой цифры вышло: счётчик показывает уже больший срок.");

    public static readonly Error CorrectionOver = Error.Conflict("report.correction_over", "Исправить цифру можно в течение суток после отправки.");

    public static readonly Error NotPublished = Error.Conflict("report.not_published", "Отчёт появится после выхода рекламы.");
}
