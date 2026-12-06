using Microsoft.Extensions.Options;
using PromoBirzha.Application.Audit;
using PromoBirzha.Domain.Audit;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Infrastructure.Messaging;
using PromoBirzha.Infrastructure.Notifications;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Payments.Providers;

/// <summary>
/// Зачисление и возврат пополнения — одинаково для всех платёжных систем. Только меняет сущности и ставит
/// проводку, уведомление и чек в текущую единицу работы; сохраняет вызывающий одним SaveChanges.
/// </summary>
internal sealed class TopUpSettlement(
    AppDbContext db,
    LedgerBook book,
    Notifier notifier,
    Outbox outbox,
    IAuditLog audit,
    IOptions<FiscalOptions> fiscal,
    TimeProvider time)
{
    /// <summary>
    /// Зачислить пополнение по проведённой попытке. false — пополнение уже не ждёт оплаты (зачислено, отменено или
    /// возвращено): тогда ничего не меняется.
    /// </summary>
    public async Task<bool> CreditAsync(TopUp topUp, ProviderPayment payment, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (!topUp.MarkSucceeded($"{payment.Provider}:{payment.ExternalId}", now))
        {
            return false;
        }

        payment.Perform(now);
        var external = await book.SystemAsync(AccountKind.External, topUp.Currency, cancellationToken);
        var wallet = await book.WalletAsync(topUp.UserId, topUp.Currency, cancellationToken);
        book.Record(Ledger.Post(
            TransactionType.TopUp,
            now,
            orderId: null,
            referenceId: topUp.Id,
            new Leg(external, -topUp.AmountMinor),
            new Leg(wallet, topUp.AmountMinor)).Value);

        if (fiscal.Value.Enabled)
        {
            var receipt = FiscalReceipt.Create(payment, FiscalReceiptKind.Sale, now);
            db.FiscalReceipts.Add(receipt);

            // Payme регистрирует чек сам по позициям из CheckPerformTransaction и присылает SetFiscalData;
            // у Click позиции отправляем мы — через очередь, чтобы сбой Click не мешал зачислению.
            if (payment.Provider == PaymentProvider.Click)
            {
                outbox.Add(MessageTypes.FiscalReceipt, new FiscalReceiptPayload(receipt.Id));
            }
        }

        var amount = MoneyText.Format(topUp.AmountMinor, topUp.Currency);
        await notifier.StageAsync(
            topUp.UserId,
            NotificationCategory.Money,
            "Баланс пополнен",
            $"Зачислено {amount} через {payment.Provider}.",
            "wallet",
            $"Оплата через {payment.Provider} прошла: на баланс зачислено {amount}. Чек об оплате появится в истории пополнений.",
            orderId: null,
            cancellationToken);
        return true;
    }

    /// <summary>
    /// Вернуть оплату после зачисления (отмена в кабинете платёжной системы). Деньги списываются с баланса компании;
    /// если их уже потратили на заказы — отказ <see cref="PaymentErrors.InsufficientFunds"/>, ничего не меняется.
    /// </summary>
    public async Task<Result> RefundAsync(TopUp topUp, ProviderPayment payment, int reason, CancellationToken cancellationToken)
    {
        if (topUp.Status != TopUpStatus.Succeeded || payment.State != ProviderPaymentState.Performed)
        {
            return Result.Failure(PaymentErrors.TopUpNotPending);
        }

        var now = time.GetUtcNow();
        var wallet = await book.WalletAsync(topUp.UserId, topUp.Currency, cancellationToken);
        var external = await book.SystemAsync(AccountKind.External, topUp.Currency, cancellationToken);
        var posted = Ledger.Post(
            TransactionType.TopUpRefund,
            now,
            orderId: null,
            referenceId: topUp.Id,
            new Leg(wallet, -topUp.AmountMinor),
            new Leg(external, topUp.AmountMinor));
        if (posted.IsFailure)
        {
            return Result.Failure(posted.Error);
        }

        book.Record(posted.Value);
        topUp.MarkRefunded(now);
        payment.CancelAfterPerform(reason, now);
        if (fiscal.Value.Enabled)
        {
            db.FiscalReceipts.Add(FiscalReceipt.Create(payment, FiscalReceiptKind.Refund, now));
        }

        var amount = MoneyText.Format(topUp.AmountMinor, topUp.Currency);
        audit.Record(AuditActions.TopUpRefunded, "top_up", topUp.Id, $"{payment.Provider}, транзакция {payment.ExternalId}: возврат {amount}, причина {reason}.");
        await notifier.StageAsync(
            topUp.UserId,
            NotificationCategory.Money,
            "Оплата пополнения возвращена",
            $"{amount} списано с баланса и возвращено через {payment.Provider}.",
            "wallet",
            $"Оплату пополнения на {amount} вернули через {payment.Provider}: сумма списана с баланса ПромоБиржи и вернётся на карту по правилам платёжной системы.",
            orderId: null,
            cancellationToken);
        return Result.Success();
    }
}
