using Microsoft.EntityFrameworkCore;
using Npgsql;
using PromoBirzha.Application.Abstractions;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Orders;
using PromoBirzha.Domain.Files;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Files;
using PromoBirzha.Infrastructure.Notifications;
using PromoBirzha.Infrastructure.Payments;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Orders;

/// <summary>Отчёт по рекламе: просмотры через 24 часа и 7 дней со слов блогера (ADR 0038). Денег не касается.</summary>
internal sealed class AdReportService(AppDbContext db, Notifier notifier, IOrderRealtime realtime, TimeProvider time) : IAdReportService
{
    private const int RemindBatch = 100;

    private static readonly System.Globalization.CultureInfo Russian = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");

    public async Task<Result<AdReportResponse>> GetAsync(Guid userId, bool isStaff, Guid orderId, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(
            o => o.Id == orderId && (isStaff || o.CompanyUserId == userId || o.BloggerUserId == userId),
            cancellationToken);
        if (order is null)
        {
            return Result.Failure<AdReportResponse>(OrderErrors.NotFound);
        }

        return Result.Success(await RespondAsync(order, userId, cancellationToken));
    }

    public async Task<Result<AdReportResponse>> SubmitAsync(Guid bloggerUserId, Guid orderId, string period, SubmitAdReportRequest request, CancellationToken cancellationToken)
    {
        var kind = period switch
        {
            "day" => AdReportPeriod.Day,
            "week" => AdReportPeriod.Week,
            _ => (AdReportPeriod?)null,
        };
        var fileIds = (request.FileIds ?? []).Distinct().ToList();
        if (request.Views is < 1 or > AdReport.MaxViews)
        {
            return Result.Failure<AdReportResponse>(FieldErrors.Single("views", "Укажите просмотры со счётчика поста целым числом."));
        }

        if (fileIds.Count > AdReport.MaxScreenshots)
        {
            return Result.Failure<AdReportResponse>(FieldErrors.Single("fileIds", $"Не больше {AdReport.MaxScreenshots} скриншотов."));
        }

        var saved = await ConflictRetry.RunAsync(db, async () =>
        {
            var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId && o.BloggerUserId == bloggerUserId, cancellationToken);
            if (order is null || kind is not { } wanted || !AdReport.PeriodsOf(order.Format).Contains(wanted))
            {
                return Result.Failure<Order>(OrderErrors.NotFound);
            }

            if (order.PublishedAt is not { } publishedAt || !Accepts(order))
            {
                return Result.Failure<Order>(AdReportErrors.NotPublished);
            }

            var reports = await db.AdReports.Where(r => r.OrderId == orderId).ToListAsync(cancellationToken);
            if (GrowthError(wanted, request.Views, reports) is { } growth)
            {
                return Result.Failure<Order>(growth);
            }

            var report = reports.Find(r => r.Period == wanted);
            if (report is null)
            {
                report = new AdReport(orderId, wanted);
                db.AdReports.Add(report);
            }

            var now = time.GetUtcNow();
            var first = report.SubmittedAt is null;
            var submitted = report.Submit(request.Views, publishedAt, now);
            if (submitted.IsFailure)
            {
                return Result.Failure<Order>(submitted.Error);
            }

            var attached = await AttachAsync(bloggerUserId, report.Id, fileIds, now, cancellationToken);
            if (attached.IsFailure)
            {
                return Result.Failure<Order>(attached.Error);
            }

            if (first)
            {
                await StageSubmittedAsync(order, wanted, request.Views, cancellationToken);
            }

            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(order);
        });
        if (saved.IsFailure)
        {
            return Result.Failure<AdReportResponse>(saved.Error);
        }

        await realtime.OrderChangedAsync(orderId, saved.Value.CompanyUserId, saved.Value.BloggerUserId, cancellationToken);
        return Result.Success(await RespondAsync(saved.Value, bloggerUserId, cancellationToken));
    }

    public async Task<int> RemindAsync(CancellationToken cancellationToken)
    {
        var sent = 0;
        foreach (var period in Enum.GetValues<AdReportPeriod>())
        {
            var now = time.GetUtcNow();
            var latest = now - AdReport.OpensAfter(period);
            var earliest = latest - AdReport.ReminderWindow;
            var due = await db.Orders.AsNoTracking()
                .Where(o => (o.Status == OrderStatus.Published || o.Status == OrderStatus.Completed)
                    && o.PublishedAt <= latest && o.PublishedAt > earliest
                    && (period == AdReportPeriod.Day || o.Format != AdFormat.Story)
                    && !db.AdReports.Any(r => r.OrderId == o.Id && r.Period == period))
                .OrderBy(o => o.PublishedAt)
                .Take(RemindBatch)
                .ToListAsync(cancellationToken);

            foreach (var order in due)
            {
                db.ChangeTracker.Clear();
                var report = new AdReport(order.Id, period);
                report.MarkReminded(now);
                db.AdReports.Add(report);
                await StageReminderAsync(order, period, cancellationToken);
                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                    sent++;
                }
                catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
                {
                    // Другой экземпляр уже напомнил, или блогер только что прислал цифру сам.
                }
            }
        }

        db.ChangeTracker.Clear();
        return sent;
    }

    /// <summary>После возврата денег по спору отчёт не просим и не принимаем; присланное раньше остаётся видно.</summary>
    private static bool Accepts(Order order) => order.Status is OrderStatus.Published or OrderStatus.Completed or OrderStatus.Disputed;

    /// <summary>Счётчик только растёт: за 7 дней не может быть меньше, чем за 24 часа. Ловит опечатку и перепутанные цифры.</summary>
    private static Error? GrowthError(AdReportPeriod period, int views, List<AdReport> reports)
    {
        var other = reports.Find(r => r.Period != period)?.Views;
        return other is not { } known ? null
            : period == AdReportPeriod.Week && views < known
                ? FieldErrors.Single("views", $"За 7 дней не может быть меньше, чем за 24 часа: там {Number(known)}.")
            : period == AdReportPeriod.Day && views > known
                ? FieldErrors.Single("views", $"За 24 часа не может быть больше, чем за 7 дней: там {Number(known)}.")
            : null;
    }

    private async Task<Result> AttachAsync(Guid userId, Guid reportId, List<Guid> fileIds, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var files = await db.StoredFiles
            .Where(f => fileIds.Contains(f.Id) || (f.Purpose == FilePurpose.ReportProof && f.AttachedTo == reportId))
            .ToListAsync(cancellationToken);
        foreach (var id in fileIds)
        {
            var file = files.Find(f => f.Id == id);
            var attached = file is null ? Result.Failure(FileErrors.NotFound) : file.AttachTo(userId, FilePurpose.ReportProof, reportId, now);
            if (attached.IsFailure)
            {
                return attached;
            }
        }

        foreach (var removed in files.Where(f => !fileIds.Contains(f.Id)))
        {
            removed.Detach();
        }

        return Result.Success();
    }

    private async Task<AdReportResponse> RespondAsync(Order order, Guid viewerId, CancellationToken cancellationToken)
    {
        if (order.PublishedAt is not { } publishedAt)
        {
            return new AdReportResponse(order.Id, []);
        }

        var reports = await db.AdReports.AsNoTracking().Where(r => r.OrderId == order.Id).ToListAsync(cancellationToken);
        var reportIds = reports.Select(r => r.Id).ToList();
        var files = (await db.StoredFiles.AsNoTracking()
                .Where(f => f.Purpose == FilePurpose.ReportProof && f.Status == FileStatus.Ready && f.AttachedTo != null && reportIds.Contains(f.AttachedTo.Value))
                .OrderBy(f => f.CreatedAt)
                .ToListAsync(cancellationToken))
            .ToLookup(f => f.AttachedTo!.Value, FileService.ToAttachment);
        var now = time.GetUtcNow();
        var accepts = Accepts(order);

        return new AdReportResponse(order.Id, AdReport.PeriodsOf(order.Format)
            .Select(period =>
            {
                var report = reports.Find(r => r.Period == period);
                var opensAt = publishedAt + AdReport.OpensAfter(period);
                var closesAt = publishedAt + AdReport.ClosesAfter(period);
                var state = report?.SubmittedAt is not null ? AdReportState.Submitted
                    : !accepts || now >= closesAt ? AdReportState.Missed
                    : now >= opensAt ? AdReportState.Open
                    : AdReportState.Upcoming;
                return new AdReportPeriodResponse(
                    (AdReportPeriodCode)(int)period,
                    state,
                    opensAt.UtcDateTime,
                    closesAt.UtcDateTime,
                    report?.Views,
                    report?.SubmittedAt?.UtcDateTime,
                    report?.CorrectedAt?.UtcDateTime,
                    accepts && order.BloggerUserId == viewerId && (state == AdReportState.Open || report?.CanCorrect(now) == true),
                    report is null ? [] : files[report.Id].ToList());
            })
            .ToList());
    }

    private Task StageReminderAsync(Order order, AdReportPeriod period, CancellationToken cancellationToken)
    {
        var term = Term(period);
        return notifier.StageAsync(
            order.BloggerUserId,
            NotificationCategory.Orders,
            $"Сколько просмотров {term}?",
            $"{order.CompanyName} ждёт цифру по рекламе от {OrderService.Day(order.PublishOn)}. Впишите просмотры со счётчика — это меньше минуты.",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            Реклама для {order.CompanyName}: прошло {(period == AdReportPeriod.Day ? "24 часа" : "7 дней")} после выхода.
            Впишите, сколько просмотров набрала публикация: {notifier.Link($"orders/{order.Id}")}

            На оплату это не влияет.
            """,
            order.Id,
            cancellationToken);
    }

    private Task StageSubmittedAsync(Order order, AdReportPeriod period, int views, CancellationToken cancellationToken)
    {
        var term = Term(period);
        return notifier.StageAsync(
            order.CompanyUserId,
            NotificationCategory.Orders,
            $"@{order.Handle}: просмотры {term} — {Number(views)}",
            "Блогер прислал цифру со счётчика публикации. Отчёт — в заказе, его можно сохранить в PDF.",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            @{order.Handle} прислал просмотры {term} после выхода: {Number(views)}.
            Публикация: {order.PublicationUrl}

            Отчёт: {notifier.Link($"orders/{order.Id}")}
            """,
            order.Id,
            cancellationToken);
    }

    private static string Term(AdReportPeriod period) => period == AdReportPeriod.Day ? "через 24 часа" : "через 7 дней";

    private static string Number(int value) => value.ToString("N0", Russian);
}
