using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Payments;

/// <summary>Виды счетов. Значения хранятся строкой — не переименовывать.</summary>
public enum AccountKind
{
    /// <summary>Кошелёк пользователя: деньги компании на заказы или заработок блогера.</summary>
    Wallet = 1,

    /// <summary>Эскроу одного заказа: деньги компании, замороженные до выхода поста.</summary>
    Escrow = 2,

    /// <summary>Комиссия платформы.</summary>
    PlatformRevenue = 3,

    /// <summary>
    /// Внешний мир: деньги у платёжного провайдера и в банке. Единственный счёт, который уходит в минус:
    /// минус здесь — это сколько денег пользователей лежит у платформы.
    /// </summary>
    External = 4,

    /// <summary>Выплаты блогерам, которые ждут перевода в банк.</summary>
    PayoutClearing = 5,
}

/// <summary>
/// Счёт двойной записи. Баланс хранится рядом с проводками ради быстрого чтения и проверки «хватает ли денег»;
/// правда — в проводках, сверку делает <c>LedgerIntegrity</c>. Версия строки (xmin) не даёт двум
/// параллельным списаниям увидеть один и тот же остаток.
/// </summary>
public sealed class LedgerAccount : Entity
{
    private LedgerAccount()
    {
    }

    private LedgerAccount(AccountKind kind, Guid? ownerId, string currency, DateTimeOffset now)
    {
        Kind = kind;
        OwnerId = ownerId;
        Currency = currency;
        CreatedAt = now;
    }

    public AccountKind Kind { get; private set; }

    /// <summary>Пользователь для кошелька, заказ для эскроу, пусто для системных счетов.</summary>
    public Guid? OwnerId { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>Остаток в минимальных единицах валюты.</summary>
    public long Balance { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public uint Version { get; private set; }

    public bool CanGoNegative => Kind == AccountKind.External;

    public static LedgerAccount WalletOf(Guid userId, string currency, DateTimeOffset now) => new(AccountKind.Wallet, userId, currency, now);

    public static LedgerAccount EscrowOf(Guid orderId, string currency, DateTimeOffset now) => new(AccountKind.Escrow, orderId, currency, now);

    public static LedgerAccount System(AccountKind kind, string currency, DateTimeOffset now)
    {
        if (kind is AccountKind.Wallet or AccountKind.Escrow)
        {
            throw new ArgumentException("Кошелёк и эскроу принадлежат пользователю или заказу.", nameof(kind));
        }

        return new LedgerAccount(kind, null, currency, now);
    }

    internal void Apply(long amount) => Balance = checked(Balance + amount);
}
