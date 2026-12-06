using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using PromoBirzha.Application.Payments;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Infrastructure.Persistence;

namespace PromoBirzha.Infrastructure.Payments.Providers;

/// <summary>Поля запроса Click как пришли (строками) — подпись считается по ним, без переформатирования.</summary>
public sealed record ClickRequest(
    string? ClickTransId,
    string? ServiceId,
    string? ClickPaydocId,
    string? MerchantTransId,
    string? MerchantPrepareId,
    string? Amount,
    string? Action,
    string? Error,
    string? ErrorNote,
    string? SignTime,
    string? SignString);

/// <summary>Ответ Click. merchant_prepare_id — в Prepare, merchant_confirm_id — в Complete.</summary>
public sealed record ClickReply(
    long? ClickTransId,
    string? MerchantTransId,
    long? MerchantPrepareId,
    long? MerchantConfirmId,
    int Error,
    string ErrorNote);

/// <summary>
/// Click SHOP API: Prepare (action=0) проверяет пополнение и заводит попытку оплаты, Complete (action=1) — зачисляет.
/// Подлинность — md5 от полей и секретного ключа. Ответ всегда HTTP 200 с кодом в error: 0 — успех, отрицательный — отказ.
/// Документация: https://docs.click.uz/en/?p=15, коды ошибок — https://docs.click.uz/en/?p=9.
/// </summary>
internal sealed class ClickShopApi(
    AppDbContext db,
    TopUpSettlement settlement,
    IOptions<ClickOptions> clickOptions,
    IOptions<PaymentsOptions> paymentsOptions,
    TimeProvider time,
    ILogger<ClickShopApi> logger)
{
    private const int Attempts = 3;

    private ClickOptions Options => clickOptions.Value;

    public Task<ClickReply> PrepareAsync(ClickRequest request, CancellationToken cancellationToken) =>
        HandleAsync(request, prepare: true, cancellationToken);

    public Task<ClickReply> CompleteAsync(ClickRequest request, CancellationToken cancellationToken) =>
        HandleAsync(request, prepare: false, cancellationToken);

    /// <summary>
    /// Prepare: md5(click_trans_id + service_id + SECRET_KEY + merchant_trans_id + amount + action + sign_time).
    /// Complete: то же, но после merchant_trans_id — merchant_prepare_id.
    /// </summary>
    internal static string Sign(ClickRequest request, string secretKey, bool prepare)
    {
        var source = string.Concat(
            request.ClickTransId,
            request.ServiceId,
            secretKey,
            request.MerchantTransId,
            prepare ? string.Empty : request.MerchantPrepareId,
            request.Amount,
            request.Action,
            request.SignTime);
        return Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(source)));
    }

    internal static bool SignatureMatches(ClickRequest request, string secretKey, bool prepare)
    {
        if (string.IsNullOrEmpty(secretKey) || string.IsNullOrEmpty(request.SignString))
        {
            return false;
        }

        var expected = Encoding.ASCII.GetBytes(Sign(request, secretKey, prepare));
        var given = Encoding.ASCII.GetBytes(request.SignString.Trim().ToLowerInvariant());
        return CryptographicOperations.FixedTimeEquals(expected, given);
    }

    private async Task<ClickReply> HandleAsync(ClickRequest request, bool prepare, CancellationToken cancellationToken)
    {
        var clickTransId = ParseLong(request.ClickTransId);
        var reply = new Replier(clickTransId, request.MerchantTransId);

        if (!paymentsOptions.Value.IsEnabled(PaymentMethod.Click) || !Options.IsConfigured)
        {
            return reply.Fail(-8, "Click is not enabled");
        }

        var serviceId = ParseLong(request.ServiceId);
        var clickError = ParseLong(request.Error);
        var action = ParseLong(request.Action);
        var prepareId = ParseLong(request.MerchantPrepareId);
        if (clickTransId is null || serviceId is null || action is null || clickError is null
            || string.IsNullOrWhiteSpace(request.MerchantTransId) || string.IsNullOrWhiteSpace(request.SignTime)
            || (!prepare && prepareId is null))
        {
            return reply.Fail(-8, "Error in request from click");
        }

        if (!SignatureMatches(request, Options.SecretKey, prepare))
        {
            return reply.Fail(-1, "SIGN CHECK FAILED!");
        }

        if (serviceId != Options.ServiceId)
        {
            return reply.Fail(-8, "Error in request from click");
        }

        if (action != (prepare ? 0 : 1))
        {
            return reply.Fail(-3, "Action not found");
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return prepare
                    ? await PrepareCoreAsync(request, reply, clickTransId.Value, cancellationToken)
                    : await CompleteCoreAsync(request, reply, clickTransId.Value, prepareId!.Value, clickError.Value, cancellationToken);
            }
            catch (DbUpdateException exception) when (attempt < Attempts && IsConflict(exception))
            {
                db.ChangeTracker.Clear();
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Click: сбой {Stage}", prepare ? "Prepare" : "Complete");
                db.ChangeTracker.Clear();
                return reply.Fail(-7, "Failed to update user");
            }
        }
    }

    private async Task<ClickReply> PrepareCoreAsync(ClickRequest request, Replier reply, long clickTransId, CancellationToken cancellationToken)
    {
        var (topUp, failure) = await FindTopUpAsync(request, reply, cancellationToken);
        if (failure is not null)
        {
            return failure;
        }

        var externalId = clickTransId.ToString(CultureInfo.InvariantCulture);
        var now = time.GetUtcNow();
        var existing = await db.ProviderPayments.FirstOrDefaultAsync(
            p => p.Provider == PaymentProvider.Click && p.ExternalId == externalId,
            cancellationToken);
        if (existing is not null)
        {
            // Повтор Prepare той же попытки — тот же ответ.
            return existing.State switch
            {
                ProviderPaymentState.Created => reply.Prepared(existing.Number),
                ProviderPaymentState.Performed => reply.Fail(-4, "Already paid"),
                _ => reply.Fail(-9, "Transaction cancelled"),
            };
        }

        switch (topUp!.Status)
        {
            case TopUpStatus.Succeeded:
                return reply.Fail(-4, "Already paid");
            case TopUpStatus.Failed or TopUpStatus.Refunded:
                return reply.Fail(-9, "Transaction cancelled");
        }

        // Новая попытка Click для того же пополнения заменяет старую незавершённую.
        var active = await db.ProviderPayments.FirstOrDefaultAsync(
            p => p.TopUpId == topUp.Id && p.State == ProviderPaymentState.Created,
            cancellationToken);
        active?.Cancel(CancelReasons.Superseded, now);
        if (active is not null)
        {
            // Сначала сохраняем отмену: иначе новая попытка упрётся в «одна незавершённая на пополнение».
            await db.SaveChangesAsync(cancellationToken);
        }

        var payment = ProviderPayment.Create(
            PaymentProvider.Click,
            externalId,
            ParseLong(request.ClickPaydocId),
            topUp.Id,
            topUp.AmountMinor,
            providerTime: null,
            now);
        db.ProviderPayments.Add(payment);
        await db.SaveChangesAsync(cancellationToken);
        return reply.Prepared(payment.Number);
    }

    private async Task<ClickReply> CompleteCoreAsync(
        ClickRequest request,
        Replier reply,
        long clickTransId,
        long prepareId,
        long clickError,
        CancellationToken cancellationToken)
    {
        var payment = await db.ProviderPayments.FirstOrDefaultAsync(
            p => p.Provider == PaymentProvider.Click && p.Number == prepareId,
            cancellationToken);
        if (payment is null || payment.ExternalId != clickTransId.ToString(CultureInfo.InvariantCulture))
        {
            return reply.Fail(-6, "Transaction does not exist");
        }

        var (topUp, failure) = await FindTopUpAsync(request, reply, cancellationToken, tracking: true);
        if (failure is not null)
        {
            return failure;
        }

        if (topUp!.Id != payment.TopUpId)
        {
            return reply.Fail(-6, "Transaction does not exist");
        }

        switch (payment.State)
        {
            case ProviderPaymentState.Performed:
                return reply.Fail(-4, "Already paid");
            case ProviderPaymentState.Cancelled or ProviderPaymentState.CancelledAfterPerform:
                return reply.Fail(-9, "Transaction cancelled");
        }

        var now = time.GetUtcNow();

        // Click сообщает, что списание не удалось: отменяем попытку и отвечаем «отменено».
        if (clickError < 0)
        {
            payment.Cancel(CancelReasons.ClickFailed, now);
            await db.SaveChangesAsync(cancellationToken);
            return reply.Fail(-9, "Transaction cancelled");
        }

        if (!await settlement.CreditAsync(topUp, payment, cancellationToken))
        {
            payment.Cancel(CancelReasons.Superseded, now);
            await db.SaveChangesAsync(cancellationToken);
            return topUp.Status == TopUpStatus.Succeeded ? reply.Fail(-4, "Already paid") : reply.Fail(-9, "Transaction cancelled");
        }

        await db.SaveChangesAsync(cancellationToken);
        return reply.Completed(payment.Number);
    }

    /// <summary>Пополнение по merchant_trans_id: есть, оплачивается через Click, сумма совпадает.</summary>
    private async Task<(TopUp? TopUp, ClickReply? Failure)> FindTopUpAsync(
        ClickRequest request,
        Replier reply,
        CancellationToken cancellationToken,
        bool tracking = false)
    {
        if (!Guid.TryParse(request.MerchantTransId, out var topUpId))
        {
            return (null, reply.Fail(-5, "User does not exist"));
        }

        var provider = nameof(PaymentMethod.Click);
        var query = tracking ? db.TopUps : db.TopUps.AsNoTracking();
        var topUp = await query.FirstOrDefaultAsync(t => t.Id == topUpId && t.Provider == provider, cancellationToken);
        if (topUp is null)
        {
            return (null, reply.Fail(-5, "User does not exist"));
        }

        if (Checkout.ParseSums(request.Amount) != topUp.AmountMinor)
        {
            return (null, reply.Fail(-2, "Incorrect parameter amount"));
        }

        return (topUp, null);
    }

    private static long? ParseLong(string? text) =>
        long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static bool IsConflict(DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException
        || exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private sealed class Replier(long? clickTransId, string? merchantTransId)
    {
        public ClickReply Prepared(long number) => new(clickTransId, merchantTransId, number, null, 0, "Success");

        public ClickReply Completed(long number) => new(clickTransId, merchantTransId, null, number, 0, "Success");

        public ClickReply Fail(int code, string note) => new(clickTransId, merchantTransId, null, null, code, note);
    }
}
