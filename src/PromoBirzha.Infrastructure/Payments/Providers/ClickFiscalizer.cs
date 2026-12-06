using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Infrastructure.Messaging;
using PromoBirzha.Infrastructure.Persistence;

namespace PromoBirzha.Infrastructure.Payments.Providers;

/// <summary>
/// Чек по оплате Click: отправить позиции в Click (он передаёт их в ОФД), затем забрать ссылку на чек.
/// Идемпотентен по статусу чека: зарегистрированный не трогает, отправленный — только опрашивает.
/// </summary>
internal sealed class ClickFiscalizer(
    AppDbContext db,
    IClickMerchantApi click,
    IOptions<FiscalOptions> fiscal,
    TimeProvider time,
    ILogger<ClickFiscalizer> logger)
{
    /// <summary>НДС, включённый в сумму: amount × p / (100 + p), округление до тийина.</summary>
    internal static long VatOf(long amountMinor, int vatPercent) =>
        vatPercent <= 0 ? 0 : (long)Math.Round(amountMinor * (decimal)vatPercent / (100 + vatPercent), MidpointRounding.AwayFromZero);

    internal static ClickFiscalItem ItemFor(long amountMinor, FiscalOptions options) => new(
        options.ItemTitle,
        options.Ikpu!,
        options.Units,
        options.PackageCode!,
        amountMinor,
        1,
        VatOf(amountMinor, options.VatPercent),
        options.VatPercent,
        string.IsNullOrWhiteSpace(options.Tin) ? null : new ClickCommissionInfo(options.Tin));

    public async Task ProcessAsync(Guid receiptId, CancellationToken cancellationToken)
    {
        var receipt = await db.FiscalReceipts.FirstOrDefaultAsync(r => r.Id == receiptId, cancellationToken);
        if (receipt is null || receipt.Provider != PaymentProvider.Click || receipt.Kind != FiscalReceiptKind.Sale
            || receipt.Status == FiscalReceiptStatus.Registered)
        {
            return;
        }

        var payment = await db.ProviderPayments.AsNoTracking().FirstAsync(p => p.Id == receipt.ProviderPaymentId, cancellationToken);
        var now = time.GetUtcNow();
        if (payment.ExternalPaymentId is not { } paymentId)
        {
            receipt.Fail(null, "Click не прислал click_paydoc_id — чек нужно оформить вручную.", now);
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        var options = fiscal.Value;
        if (receipt.Status is FiscalReceiptStatus.Pending or FiscalReceiptStatus.Failed)
        {
            if (!options.Enabled || !options.IsComplete)
            {
                receipt.Fail(null, "Фискализация не настроена (Fiscal:Ikpu, Fiscal:PackageCode).", now);
                await db.SaveChangesAsync(cancellationToken);
                return;
            }

            var result = await click.SubmitItemsAsync(paymentId, [ItemFor(receipt.AmountMinor, options)], receipt.AmountMinor, cancellationToken);
            if (result.ErrorCode != 0)
            {
                logger.LogWarning("Click: чек {ReceiptId} не принят: {Code} {Note}", receipt.Id, result.ErrorCode, result.ErrorNote);
                receipt.Fail(result.ErrorCode, result.ErrorNote, now);
                await db.SaveChangesAsync(cancellationToken);
                return;
            }

            receipt.MarkSubmitted(now);
            await db.SaveChangesAsync(cancellationToken);
        }

        await PollAsync(receipt, paymentId, cancellationToken);
    }

    /// <summary>Забрать ссылку на чек. ОФД регистрирует не сразу — если ссылки ещё нет, проверит сверка.</summary>
    public async Task PollAsync(FiscalReceipt receipt, long paymentId, CancellationToken cancellationToken)
    {
        var qr = await click.GetQrCodeUrlAsync(paymentId, cancellationToken);
        if (Uri.TryCreate(qr, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            receipt.Register(qr!, null, null, null, null, 0, time.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}

/// <summary>Очередь payments.fiscal: чеки Click отправляются вне запроса Complete — сбой Click не мешает зачислению.</summary>
internal sealed class ClickFiscalConsumer(
    IServiceScopeFactory scopes,
    RabbitMqConnection rabbit,
    IOptions<MessagingOptions> options,
    ILogger<ClickFiscalConsumer> logger) : QueueConsumer(scopes, rabbit, options, logger)
{
    protected override ushort Prefetch => 2;

    protected override string Queue => Topology.FiscalQueue;

    protected override Task HandleAsync(IServiceProvider services, Guid messageId, string body, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<FiscalReceiptPayload>(body, MessageJson.Options)
            ?? throw new InvalidOperationException("Пустое сообщение о чеке.");
        return services.GetRequiredService<ClickFiscalizer>().ProcessAsync(payload.ReceiptId, cancellationToken);
    }
}
