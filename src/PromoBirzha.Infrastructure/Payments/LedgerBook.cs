using Microsoft.EntityFrameworkCore;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Infrastructure.Persistence;

namespace PromoBirzha.Infrastructure.Payments;

/// <summary>Достаёт счета (и создаёт при первом обращении) и складывает проводки в контекст.</summary>
internal sealed class LedgerBook(AppDbContext db, TimeProvider time)
{
    public Task<LedgerAccount> WalletAsync(Guid userId, string currency, CancellationToken cancellationToken) =>
        GetOrCreateAsync(AccountKind.Wallet, userId, currency, () => LedgerAccount.WalletOf(userId, currency, time.GetUtcNow()), cancellationToken);

    public Task<LedgerAccount> EscrowAsync(Guid orderId, string currency, CancellationToken cancellationToken) =>
        GetOrCreateAsync(AccountKind.Escrow, orderId, currency, () => LedgerAccount.EscrowOf(orderId, currency, time.GetUtcNow()), cancellationToken);

    public Task<LedgerAccount> SystemAsync(AccountKind kind, string currency, CancellationToken cancellationToken) =>
        GetOrCreateAsync(kind, null, currency, () => LedgerAccount.System(kind, currency, time.GetUtcNow()), cancellationToken);

    public Task<LedgerAccount?> FindWalletAsync(Guid userId, string currency, CancellationToken cancellationToken) =>
        db.LedgerAccounts.FirstOrDefaultAsync(a => a.Kind == AccountKind.Wallet && a.OwnerId == userId && a.Currency == currency, cancellationToken);

    public void Record(LedgerTransaction transaction) => db.LedgerTransactions.Add(transaction);

    private async Task<LedgerAccount> GetOrCreateAsync(
        AccountKind kind,
        Guid? ownerId,
        string currency,
        Func<LedgerAccount> create,
        CancellationToken cancellationToken)
    {
        // Счёт мог быть создан в этой же операции (эскроу нового заказа) — он ещё не в базе.
        var local = db.LedgerAccounts.Local.FirstOrDefault(a => a.Kind == kind && a.OwnerId == ownerId && a.Currency == currency);
        if (local is not null)
        {
            return local;
        }

        var stored = await db.LedgerAccounts.FirstOrDefaultAsync(
            a => a.Kind == kind && a.OwnerId == ownerId && a.Currency == currency,
            cancellationToken);
        if (stored is not null)
        {
            return stored;
        }

        // Два первых обращения одновременно: второе упадёт на уникальном индексе, ConflictRetry повторит операцию.
        var account = create();
        db.LedgerAccounts.Add(account);
        return account;
    }
}
