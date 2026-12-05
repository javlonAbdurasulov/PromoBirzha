using Microsoft.EntityFrameworkCore;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Payments;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Payments;

internal sealed class PayoutAdminService(
    AppDbContext db,
    LedgerBook book,
    RequisitesProtection requisites,
    Notifier notifier,
    TimeProvider time) : IPayoutAdminService
{
    public async Task<IReadOnlyList<StaffPayoutResponse>> ListAsync(PayoutState? status, CancellationToken cancellationToken)
    {
        var query = db.Payouts.AsNoTracking();
        if (status is { } state)
        {
            var domain = (PayoutStatus)(int)state;
            query = query.Where(p => p.Status == domain);
        }

        var rows = await query
            .OrderBy(p => p.CreatedAt)
            .Take(200)
            .Join(db.Users, p => p.UserId, u => u.Id, (p, u) => new { Payout = p, u.Email })
            .ToListAsync(cancellationToken);

        return rows.Select(row => new StaffPayoutResponse(
                row.Payout.Id,
                row.Payout.UserId,
                row.Email,
                MoneyDto.From(Money.Create(row.Payout.AmountMinor, Currency.FromCode(row.Payout.Currency).Value)),
                WalletService.StateOf(row.Payout.Status),
                requisites.Unprotect(row.Payout.ProtectedRequisites),
                row.Payout.BankReference,
                row.Payout.RejectReason,
                row.Payout.CreatedAt.UtcDateTime,
                row.Payout.ProcessedAt?.UtcDateTime))
            .ToList();
    }

    public async Task<Result> MarkPaidAsync(Guid staffId, Guid payoutId, MarkPayoutPaidRequest request, CancellationToken cancellationToken)
    {
        var reference = request.BankReference?.Trim() ?? string.Empty;
        if (reference.Length is < 1 or > Payout.MaxBankReferenceLength)
        {
            return Result.Failure(FieldErrors.Single("bankReference", "Номер платёжного поручения из банка."));
        }

        Payout? paid = null;
        var result = await ConflictRetry.RunUnitAsync(db, async () =>
        {
            var payout = await db.Payouts.FirstOrDefaultAsync(p => p.Id == payoutId, cancellationToken);
            if (payout is null)
            {
                return Result.Failure(PaymentErrors.PayoutNotFound);
            }

            var now = time.GetUtcNow();
            if (!payout.MarkPaid(staffId, reference, now))
            {
                return Result.Failure(PaymentErrors.PayoutNotRequested);
            }

            var clearing = await book.SystemAsync(AccountKind.PayoutClearing, payout.Currency, cancellationToken);
            var external = await book.SystemAsync(AccountKind.External, payout.Currency, cancellationToken);
            book.Record(Ledger.Post(
                TransactionType.PayoutPaid,
                now,
                orderId: null,
                referenceId: payout.Id,
                new Leg(clearing, -payout.AmountMinor),
                new Leg(external, payout.AmountMinor)).Value);

            await db.SaveChangesAsync(cancellationToken);
            paid = payout;
            return Result.Success();
        });

        if (result.IsSuccess && paid is not null)
        {
            await notifier.SendAsync(
                paid.UserId,
                "Выплата отправлена",
                $"""
                Здравствуйте!

                Мы отправили {MoneyText.Format(paid.AmountMinor, paid.Currency)} на {paid.MaskedRequisites}.
                Номер платёжного поручения: {paid.BankReference}. Обычно деньги приходят в течение банковского дня.
                """,
                cancellationToken);
        }

        return result;
    }

    public async Task<Result> RejectAsync(Guid staffId, Guid payoutId, RejectPayoutRequest request, CancellationToken cancellationToken)
    {
        var reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length is < 3 or > Payout.MaxRejectReasonLength)
        {
            return Result.Failure(FieldErrors.Single("reason", $"Напишите блогеру, что исправить, — до {Payout.MaxRejectReasonLength} символов."));
        }

        Payout? rejected = null;
        var result = await ConflictRetry.RunUnitAsync(db, async () =>
        {
            var payout = await db.Payouts.FirstOrDefaultAsync(p => p.Id == payoutId, cancellationToken);
            if (payout is null)
            {
                return Result.Failure(PaymentErrors.PayoutNotFound);
            }

            var now = time.GetUtcNow();
            if (!payout.Reject(staffId, reason, now))
            {
                return Result.Failure(PaymentErrors.PayoutNotRequested);
            }

            var clearing = await book.SystemAsync(AccountKind.PayoutClearing, payout.Currency, cancellationToken);
            var wallet = await book.WalletAsync(payout.UserId, payout.Currency, cancellationToken);
            book.Record(Ledger.Post(
                TransactionType.PayoutReturned,
                now,
                orderId: null,
                referenceId: payout.Id,
                new Leg(clearing, -payout.AmountMinor),
                new Leg(wallet, payout.AmountMinor)).Value);

            await db.SaveChangesAsync(cancellationToken);
            rejected = payout;
            return Result.Success();
        });

        if (result.IsSuccess && rejected is not null)
        {
            await notifier.SendAsync(
                rejected.UserId,
                "Выплата не прошла",
                $"""
                Здравствуйте!

                Выплату {MoneyText.Format(rejected.AmountMinor, rejected.Currency)} на {rejected.MaskedRequisites} не удалось отправить.
                Причина: {rejected.RejectReason}

                Деньги вернулись на баланс. Проверьте реквизиты и закажите выплату снова: {notifier.Link("wallet")}
                """,
                cancellationToken);
        }

        return result;
    }

    public async Task<LedgerCheckResponse> CheckLedgerAsync(CancellationToken cancellationToken)
    {
        var sum = await db.LedgerAccounts.SumAsync(a => (long?)a.Balance, cancellationToken) ?? 0;
        var mismatched = await db.LedgerAccounts.CountAsync(
            a => a.Balance != (db.LedgerEntries.Where(e => e.AccountId == a.Id).Sum(e => (long?)e.Amount) ?? 0),
            cancellationToken);
        return new LedgerCheckResponse(sum == 0 && mismatched == 0, sum, mismatched);
    }
}
