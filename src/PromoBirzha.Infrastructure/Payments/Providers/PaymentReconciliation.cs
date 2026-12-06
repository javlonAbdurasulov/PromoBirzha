using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Audit;
using PromoBirzha.Application.Payments;
using PromoBirzha.Domain.Audit;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Domain.Users;
using PromoBirzha.Infrastructure.Notifications;
using PromoBirzha.Infrastructure.Persistence;

namespace PromoBirzha.Infrastructure.Payments.Providers;

/// <summary>
/// Ежедневная сверка денег (ADR 0016). Сначала закрывает по сроку то, что уже не оплатят, затем сверяет
/// попытки оплаты ↔ пополнения ↔ проводки ↔ чеки за последние дни. Расхождения пишет в отчёт и журнал
/// и сообщает администраторам. Ничего не исправляет сама — только сообщает.
/// </summary>
internal sealed partial class PaymentReconciliation(
    AppDbContext db,
    ClickFiscalizer fiscalizer,
    Notifier notifier,
    IAuditLog audit,
    IOptions<PaymentsOptions> payments,
    IOptions<FiscalOptions> fiscal,
    TimeProvider time,
    ILogger<PaymentReconciliation> logger) : IReconciliationService
{
    /// <summary>Сколько дней назад смотрим при сверке: день плюс запас на поздние уведомления провайдеров.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(3);

    /// <summary>Чек должен быть зарегистрирован в течение суток.</summary>
    public static readonly TimeSpan ReceiptDeadline = TimeSpan.FromHours(24);

    private const int MaxIssues = 200;

    public async Task<ReconciliationReportResponse> RunAsync(string trigger, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var issues = new List<string>();
        var cleanedUp = await CleanUpAsync(now, cancellationToken);
        var checkedPayments = await CheckPaymentsAsync(now, issues, cancellationToken);
        await CheckReceiptsAsync(now, issues, cancellationToken);
        await CheckLedgerAsync(issues, cancellationToken);

        if (issues.Count > MaxIssues)
        {
            var hidden = issues.Count - MaxIssues;
            issues = [.. issues.Take(MaxIssues), $"…и ещё {hidden}."];
        }

        db.ChangeTracker.Clear();
        var report = ReconciliationReport.Create(now, trigger, checkedPayments, cleanedUp, issues);
        db.ReconciliationReports.Add(report);
        if (issues.Count > 0)
        {
            audit.Record(AuditActions.PaymentsDiscrepancy, "reconciliation", report.Id, $"Расхождений: {issues.Count}. Первое: {issues[0]}");
            var admins = await db.Users.AsNoTracking().Where(u => u.Role == UserRole.Admin).Select(u => u.Id).ToListAsync(cancellationToken);
            foreach (var admin in admins)
            {
                await notifier.StageAsync(
                    admin,
                    NotificationCategory.Money,
                    "Сверка платежей: есть расхождения",
                    $"Найдено расхождений: {issues.Count}. Проверьте отчёт сверки.",
                    "admin/payments",
                    $"Ежедневная сверка платежей нашла расхождений: {issues.Count}. Первое: {issues[0]} Полный список — в разделе «Платежи» админки.",
                    orderId: null,
                    cancellationToken);
            }

            LogIssues(logger, issues.Count);
        }

        await db.SaveChangesAsync(cancellationToken);
        return ToResponse(report);
    }

    public async Task<IReadOnlyList<ReconciliationReportResponse>> RecentAsync(CancellationToken cancellationToken)
    {
        var reports = await db.ReconciliationReports.AsNoTracking()
            .OrderByDescending(r => r.RanAt)
            .Take(30)
            .ToListAsync(cancellationToken);
        return reports.Select(ToResponse).ToList();
    }

    /// <summary>
    /// Закрыть по сроку: попытки Payme старше 12 часов и Click старше ClickPrepareMinutes без Complete,
    /// затем пополнения, которые ждут оплаты дольше PendingTopUpHours и у которых не осталось незавершённых попыток.
    /// </summary>
    private async Task<int> CleanUpAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var paymeBefore = now - ProviderPayment.PaymeTimeout;
        var clickBefore = now - TimeSpan.FromMinutes(payments.Value.ClickPrepareMinutes);
        var stale = await db.ProviderPayments
            .Where(p => p.State == ProviderPaymentState.Created
                && ((p.Provider == PaymentProvider.Payme && p.CreatedAt < paymeBefore)
                    || (p.Provider == PaymentProvider.Click && p.CreatedAt < clickBefore)))
            .Take(500)
            .ToListAsync(cancellationToken);
        var cleaned = 0;
        foreach (var payment in stale)
        {
            payment.Cancel(CancelReasons.Timeout, now);
            cleaned += await TrySaveAsync(cancellationToken) ? 1 : 0;
        }

        var topUpsBefore = now - TimeSpan.FromHours(payments.Value.PendingTopUpHours);
        var pending = await db.TopUps
            .Where(t => t.Status == TopUpStatus.Pending && t.CreatedAt < topUpsBefore
                && !db.ProviderPayments.Any(p => p.TopUpId == t.Id && p.State == ProviderPaymentState.Created))
            .Take(500)
            .ToListAsync(cancellationToken);
        foreach (var topUp in pending)
        {
            topUp.MarkFailed(now);
            cleaned += await TrySaveAsync(cancellationToken) ? 1 : 0;
        }

        return cleaned;
    }

    /// <summary>Попытка оплаты ↔ пополнение ↔ проводка. Возвращает, сколько попыток проверено.</summary>
    private async Task<int> CheckPaymentsAsync(DateTimeOffset now, List<string> issues, CancellationToken cancellationToken)
    {
        var since = now - Window;
        var attempts = await db.ProviderPayments.AsNoTracking()
            .Where(p => p.CreatedAt >= since || p.PerformedAt >= since || p.CancelledAt >= since)
            .ToListAsync(cancellationToken);

        var paid = attempts.Where(p => p.State is ProviderPaymentState.Performed or ProviderPaymentState.CancelledAfterPerform).ToList();
        var topUpIds = paid.Select(p => p.TopUpId)
            .Concat(await db.TopUps.AsNoTracking()
                .Where(t => t.CompletedAt >= since && t.Provider != nameof(PaymentMethod.Sandbox)
                    && (t.Status == TopUpStatus.Succeeded || t.Status == TopUpStatus.Refunded))
                .Select(t => t.Id)
                .ToListAsync(cancellationToken))
            .Distinct()
            .ToList();

        var topUps = await db.TopUps.AsNoTracking().Where(t => topUpIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, cancellationToken);
        var allPaid = await db.ProviderPayments.AsNoTracking()
            .Where(p => topUpIds.Contains(p.TopUpId)
                && (p.State == ProviderPaymentState.Performed || p.State == ProviderPaymentState.CancelledAfterPerform))
            .ToListAsync(cancellationToken);

        // Сумма зачислений и возвратов по пополнению из проводок (положительная нога — на кошелёк или наружу).
        var postings = await (
                from transaction in db.LedgerTransactions
                where transaction.ReferenceId != null && topUpIds.Contains(transaction.ReferenceId.Value)
                    && (transaction.Type == TransactionType.TopUp || transaction.Type == TransactionType.TopUpRefund)
                join entry in db.LedgerEntries on transaction.Id equals entry.TransactionId
                where entry.Amount > 0
                group entry by new { TopUpId = transaction.ReferenceId!.Value, transaction.Type } into g
                select new { g.Key.TopUpId, g.Key.Type, Sum = g.Sum(e => e.Amount), Count = g.Count() })
            .ToListAsync(cancellationToken);

        long Posted(Guid topUpId, TransactionType type) => postings.Where(p => p.TopUpId == topUpId && p.Type == type).Sum(p => p.Sum);

        foreach (var topUpId in topUpIds)
        {
            if (!topUps.TryGetValue(topUpId, out var topUp))
            {
                issues.Add($"Попытка оплаты ссылается на несуществующее пополнение {topUpId}.");
                continue;
            }

            var label = $"Пополнение {topUp.Id} ({topUp.Provider}, {MoneyText.Format(topUp.AmountMinor, topUp.Currency)})";
            var forTopUp = allPaid.Where(p => p.TopUpId == topUpId).ToList();
            if (forTopUp.Count == 0)
            {
                issues.Add($"{label}: зачислено, но оплаченной попытки у платёжной системы нет.");
            }
            else if (forTopUp.Count > 1)
            {
                issues.Add($"{label}: оплачено несколько раз — {string.Join(", ", forTopUp.Select(p => $"{p.Provider} {p.ExternalId}"))}. Лишние оплаты нужно вернуть.");
            }

            foreach (var payment in forTopUp.Where(p => p.AmountMinor != topUp.AmountMinor))
            {
                issues.Add($"{label}: сумма попытки {payment.Provider} {payment.ExternalId} — {MoneyText.Format(payment.AmountMinor, topUp.Currency)}.");
            }

            var credited = Posted(topUpId, TransactionType.TopUp);
            var refunded = Posted(topUpId, TransactionType.TopUpRefund);
            var expectedRefund = topUp.Status == TopUpStatus.Refunded ? topUp.AmountMinor : 0;
            var expectedCredit = topUp.Status is TopUpStatus.Succeeded or TopUpStatus.Refunded ? topUp.AmountMinor : 0;
            if (credited != expectedCredit)
            {
                issues.Add($"{label}: статус {topUp.Status}, а на баланс по проводкам зачислено {MoneyText.Format(credited, topUp.Currency)}.");
            }

            if (refunded != expectedRefund)
            {
                issues.Add($"{label}: статус {topUp.Status}, а возвращено по проводкам {MoneyText.Format(refunded, topUp.Currency)}.");
            }

            var performed = forTopUp.Any(p => p.State == ProviderPaymentState.Performed);
            var cancelledAfter = forTopUp.Any(p => p.State == ProviderPaymentState.CancelledAfterPerform);
            if (topUp.Status == TopUpStatus.Succeeded && !performed && forTopUp.Count > 0)
            {
                issues.Add($"{label}: зачислено, но оплата у платёжной системы отменена.");
            }

            if (topUp.Status == TopUpStatus.Refunded && !cancelledAfter)
            {
                issues.Add($"{label}: возвращено у нас, но у платёжной системы оплата не отменена.");
            }

            if (topUp.Status is TopUpStatus.Pending or TopUpStatus.Failed && forTopUp.Count > 0)
            {
                issues.Add($"{label}: платёжная система провела оплату, а пополнение в статусе {topUp.Status} — деньги не зачислены.");
            }
        }

        return attempts.Count;
    }

    /// <summary>Чеки: каждый должен быть зарегистрирован за сутки. Отправленные в Click сначала переспрашиваем.</summary>
    private async Task CheckReceiptsAsync(DateTimeOffset now, List<string> issues, CancellationToken cancellationToken)
    {
        var receipts = await db.FiscalReceipts
            .Where(r => r.Status != FiscalReceiptStatus.Registered)
            .OrderBy(r => r.CreatedAt)
            .Take(500)
            .ToListAsync(cancellationToken);
        if (receipts.Count == 0)
        {
            return;
        }

        var paymentIds = receipts.Select(r => r.ProviderPaymentId).ToList();
        var paymentNumbers = await db.ProviderPayments.AsNoTracking()
            .Where(p => paymentIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.ExternalPaymentId, cancellationToken);

        foreach (var receipt in receipts)
        {
            if (receipt.Provider == PaymentProvider.Click && receipt.Kind == FiscalReceiptKind.Sale && fiscal.Value.Enabled
                && paymentNumbers.GetValueOrDefault(receipt.ProviderPaymentId) is { } paymentId)
            {
                try
                {
                    if (receipt.Status == FiscalReceiptStatus.Submitted)
                    {
                        await fiscalizer.PollAsync(receipt, paymentId, cancellationToken);
                    }
                    else
                    {
                        await fiscalizer.ProcessAsync(receipt.Id, cancellationToken);
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    LogReceiptRetryFailed(logger, receipt.Id, exception);
                }
            }

            if (receipt.Status == FiscalReceiptStatus.Registered)
            {
                continue;
            }

            var kind = receipt.Kind == FiscalReceiptKind.Sale ? "оплаты" : "возврата";
            var amount = MoneyText.Format(receipt.AmountMinor, "UZS");
            if (receipt.Status == FiscalReceiptStatus.Failed)
            {
                issues.Add($"Чек {kind} {receipt.Id} ({receipt.Provider}, {amount}) не зарегистрирован: {receipt.Error}");
            }
            else if (now - receipt.CreatedAt > ReceiptDeadline)
            {
                issues.Add($"Чек {kind} {receipt.Id} ({receipt.Provider}, {amount}) не зарегистрирован больше суток.");
            }
        }
    }

    private async Task CheckLedgerAsync(List<string> issues, CancellationToken cancellationToken)
    {
        var sum = await db.LedgerAccounts.SumAsync(a => (long?)a.Balance, cancellationToken) ?? 0;
        if (sum != 0)
        {
            issues.Add(string.Create(CultureInfo.InvariantCulture, $"Сумма всех счетов не ноль: {sum} тийинов."));
        }
    }

    private async Task<bool> TrySaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            // Платёжная система как раз прислала уведомление — её решение главнее, закроем в следующий раз.
            db.ChangeTracker.Clear();
            return false;
        }
    }

    private static ReconciliationReportResponse ToResponse(ReconciliationReport report) => new(
        report.Id,
        report.RanAt.UtcDateTime,
        report.Trigger,
        report.CheckedPayments,
        report.CleanedUp,
        report.IssueCount,
        report.Issues.Length == 0 ? [] : report.Issues.Split('\n'));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Сверка платежей: расхождений {Count}.")]
    private static partial void LogIssues(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Сверка платежей: не удалось переотправить чек {ReceiptId}.")]
    private static partial void LogReceiptRetryFailed(ILogger logger, Guid receiptId, Exception exception);
}

/// <summary>Запускает сверку раз в сутки в Payments:ReconcileHour по Ташкенту. -1 — не запускать (тесты, разработка).</summary>
internal sealed partial class PaymentReconciliationWorker(
    IServiceScopeFactory scopes,
    IOptions<PaymentsOptions> options,
    TimeProvider time,
    ILogger<PaymentReconciliationWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Tashkent = TimeSpan.FromHours(5);

    internal static TimeSpan DelayUntilNext(DateTimeOffset now, int hour)
    {
        var local = now.ToOffset(Tashkent);
        var next = new DateTimeOffset(local.Year, local.Month, local.Day, hour, 0, 0, Tashkent);
        if (next <= local)
        {
            next = next.AddDays(1);
        }

        return next - local;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var hour = options.Value.ReconcileHour;
        if (hour < 0)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(DelayUntilNext(time.GetUtcNow(), hour), time, stoppingToken);
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var report = await scope.ServiceProvider.GetRequiredService<IReconciliationService>().RunAsync("schedule", stoppingToken);
                LogDone(logger, report.CheckedPayments, report.IssueCount);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogFailed(logger, exception);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Сверка платежей: проверено попыток {CheckedPayments}, расхождений {Issues}.")]
    private static partial void LogDone(ILogger logger, int checkedPayments, int issues);

    [LoggerMessage(Level = LogLevel.Error, Message = "Сверка платежей упала — повторим завтра; запустить вручную можно в админке.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
