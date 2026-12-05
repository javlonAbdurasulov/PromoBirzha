using PromoBirzha.Domain.Payments;

namespace PromoBirzha.UnitTests;

public sealed class LedgerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Posting_moves_money_and_records_balances_after()
    {
        var external = LedgerAccount.System(AccountKind.External, "UZS", Now);
        var wallet = LedgerAccount.WalletOf(Guid.CreateVersion7(), "UZS", Now);

        var transaction = Ledger.Post(TransactionType.TopUp, Now, null, null, new Leg(external, -500), new Leg(wallet, 500)).Value;

        Assert.Equal(-500, external.Balance);
        Assert.Equal(500, wallet.Balance);
        Assert.Equal(0, transaction.Entries.Sum(e => e.Amount));
        Assert.Equal(500, transaction.Entries.Single(e => e.AccountId == wallet.Id).BalanceAfter);
    }

    [Fact]
    public void Wallet_cannot_go_below_zero_and_nothing_changes_on_failure()
    {
        var wallet = LedgerAccount.WalletOf(Guid.CreateVersion7(), "UZS", Now);
        var escrow = LedgerAccount.EscrowOf(Guid.CreateVersion7(), "UZS", Now);

        var result = Ledger.Post(TransactionType.OrderHold, Now, null, null, new Leg(wallet, -1), new Leg(escrow, 1));

        Assert.True(result.IsFailure);
        Assert.Equal(PaymentErrors.InsufficientFunds, result.Error);
        Assert.Equal(0, wallet.Balance);
        Assert.Equal(0, escrow.Balance);
    }

    [Fact]
    public void Unbalanced_or_mixed_currency_posting_is_a_bug()
    {
        var external = LedgerAccount.System(AccountKind.External, "UZS", Now);
        var wallet = LedgerAccount.WalletOf(Guid.CreateVersion7(), "UZS", Now);
        var dollars = LedgerAccount.WalletOf(Guid.CreateVersion7(), "USD", Now);

        Assert.Throws<InvalidOperationException>(() => Ledger.Post(TransactionType.TopUp, Now, null, null, new Leg(external, -500), new Leg(wallet, 400)));
        Assert.Throws<InvalidOperationException>(() => Ledger.Post(TransactionType.TopUp, Now, null, null, new Leg(external, -500), new Leg(dollars, 500)));
        Assert.Throws<ArgumentException>(() => Ledger.Post(TransactionType.TopUp, Now, null, null, new Leg(external, 0), new Leg(wallet, 0)));
        Assert.Throws<ArgumentException>(() => LedgerAccount.System(AccountKind.Wallet, "UZS", Now));
    }

    [Fact]
    public void Top_up_succeeds_once()
    {
        var topUp = TopUp.Create(Guid.CreateVersion7(), 100, "UZS", "Sandbox", Now);

        Assert.True(topUp.MarkSucceeded("p-1", Now));
        Assert.False(topUp.MarkSucceeded("p-1", Now));
        Assert.False(topUp.MarkFailed(Now));
        Assert.Equal(TopUpStatus.Succeeded, topUp.Status);
    }
}
