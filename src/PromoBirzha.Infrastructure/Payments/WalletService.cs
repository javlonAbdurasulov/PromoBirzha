using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Payments;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Infrastructure.Notifications;
using PromoBirzha.Infrastructure.Payments.Providers;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.Infrastructure.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Payments;

internal sealed partial class WalletService(
    AppDbContext db,
    LedgerBook book,
    RequisitesProtection requisites,
    Notifier notifier,
    IOptions<PaymentsOptions> payments,
    IOptions<PaymeOptions> payme,
    IOptions<ClickOptions> click,
    IOptions<MarketOptions> market,
    TimeProvider time) : IWalletService
{
    public const int OperationsPageSize = 20;

    private PaymentsOptions Payments => payments.Value;

    private string CurrencyCode => market.Value.Currency;

    private Currency Currency => market.Value.GetCurrency();

    public async Task<WalletResponse> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var wallet = await book.FindWalletAsync(userId, CurrencyCode, cancellationToken);

        // У компании — замороженное в открытых заказах (заявки без оплаты не в счёт, ADR 0022);
        // у блогера — что придёт за принятые и оплаченные заказы.
        var held = await db.Orders
            .Where(o => o.CompanyUserId == userId && o.Currency == CurrencyCode && !o.PaymentDue
                && (o.Status == OrderStatus.AwaitingBlogger || o.Status == OrderStatus.Accepted
                    || o.Status == OrderStatus.Published || o.Status == OrderStatus.Disputed))
            .SumAsync(o => (long?)(o.PriceMinor - o.CashMinor), cancellationToken) ?? 0;

        // Наличная часть мимо платформы: у блогера в «придёт» — часть через сайт минус сбор (и комиссия старых заказов).
        var incoming = await db.Orders
            .Where(o => o.BloggerUserId == userId && o.Currency == CurrencyCode && !o.PaymentDue
                && (o.Status == OrderStatus.Accepted || o.Status == OrderStatus.Published))
            .Select(o => new { Online = o.PriceMinor - o.CashMinor, o.CommissionBasisPoints, o.PlatformFeeMinor })
            .ToListAsync(cancellationToken);
        var expected = incoming.Sum(o => o.Online - (o.Online * o.CommissionBasisPoints / 10_000) - o.PlatformFeeMinor);

        var payoutsInProgress = await db.Payouts
            .Where(p => p.UserId == userId && p.Status == PayoutStatus.Requested && p.Currency == CurrencyCode)
            .SumAsync(p => (long?)p.AmountMinor, cancellationToken) ?? 0;

        return new WalletResponse(
            Money(wallet?.Balance ?? 0),
            Money(held + expected),
            Money(payoutsInProgress),
            Money(Payments.PlatformFeeMinor(Currency)),
            Money(ToMinor(Payments.MinTopUpSums)),
            Money(ToMinor(Payments.MinPayoutSums)),
            Payments.EnabledMethods,
            Money(held),
            Money(expected));
    }

    public async Task<Result<OperationsPageResponse>> OperationsAsync(Guid userId, int page, CancellationToken cancellationToken)
    {
        if (page is < 1 or > 1000)
        {
            return Result.Failure<OperationsPageResponse>(FieldErrors.Single("page", "Число от 1 до 1000."));
        }

        var wallet = await book.FindWalletAsync(userId, CurrencyCode, cancellationToken);
        if (wallet is null)
        {
            return Result.Success(new OperationsPageResponse([], 0, page, OperationsPageSize));
        }

        // В истории — только то, что случилось на самом деле: пополнения, выплаты, оплата за пост, сбор.
        // Заморозка под заказ показывается, только когда заказ выполнен (деньги ушли блогеру); пока он открыт —
        // она видна в «В заказах», а заморозки с возвратом (отказ, отмена, спор в пользу компании) не показываются вовсе.
        var query =
            from entry in db.LedgerEntries
            where entry.AccountId == wallet.Id
            join transaction in db.LedgerTransactions on entry.TransactionId equals transaction.Id
            where transaction.Type != TransactionType.OrderRefund
                && (transaction.Type != TransactionType.OrderHold
                    || db.Orders.Any(o => o.Id == transaction.OrderId && o.Status == OrderStatus.Completed))
            select new { entry.Id, transaction.Type, entry.Amount, entry.BalanceAfter, transaction.OrderId, transaction.ReferenceId, transaction.CreatedAt };

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Skip((page - 1) * OperationsPageSize)
            .Take(OperationsPageSize)
            .ToListAsync(cancellationToken);

        var items = rows
            .Select(r => new OperationResponse(
                r.Id,
                KindOf(r.Type),
                Money(r.Amount),
                Money(r.BalanceAfter),
                r.OrderId,
                r.CreatedAt.UtcDateTime,
                r.Type is TransactionType.TopUp or TransactionType.TopUpRefund ? r.ReferenceId : null))
            .ToList();
        return Result.Success(new OperationsPageResponse(items, total, page, OperationsPageSize));
    }

    public async Task<Result<TopUpResponse>> CreateTopUpAsync(Guid userId, CreateTopUpRequest request, CancellationToken cancellationToken)
    {
        var amount = ParseAmount(request.Amount, "amount", ToMinor(Payments.MinTopUpSums), ToMinor(Payments.MaxTopUpSums));
        if (amount.IsFailure)
        {
            return Result.Failure<TopUpResponse>(amount.Error);
        }

        var method = request.Method ?? Payments.EnabledMethods[0];
        if (!Enum.IsDefined(method) || !Payments.IsEnabled(method))
        {
            return Result.Failure<TopUpResponse>(FieldErrors.Single(
                "method",
                $"Способ оплаты недоступен. Доступны: {string.Join(", ", Payments.EnabledMethods)}."));
        }

        var topUp = TopUp.Create(userId, amount.Value, CurrencyCode, method.ToString(), time.GetUtcNow());
        db.TopUps.Add(topUp);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(ToResponse(topUp, []));
    }

    public async Task<IReadOnlyList<TopUpResponse>> TopUpsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var topUps = await db.TopUps.AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedAt)
            .Take(50)
            .ToListAsync(cancellationToken);
        var receipts = await ReceiptsAsync(topUps.Select(t => t.Id).ToList(), cancellationToken);
        return topUps.Select(t => ToResponse(t, receipts)).ToList();
    }

    public async Task<Result<TopUpResponse>> GetTopUpAsync(Guid userId, Guid topUpId, CancellationToken cancellationToken)
    {
        var topUp = await db.TopUps.AsNoTracking().FirstOrDefaultAsync(t => t.Id == topUpId && t.UserId == userId, cancellationToken);
        return topUp is null
            ? Result.Failure<TopUpResponse>(PaymentErrors.TopUpNotFound)
            : Result.Success(ToResponse(topUp, await ReceiptsAsync([topUp.Id], cancellationToken)));
    }

    public async Task<Result<TopUpResponse>> CompleteSandboxTopUpAsync(Guid userId, Guid topUpId, CancellationToken cancellationToken)
    {
        if (!Payments.SandboxEnabled)
        {
            return Result.Failure<TopUpResponse>(PaymentErrors.SandboxDisabled);
        }

        var result = await ConflictRetry.RunAsync(db, async () =>
        {
            // Пополнение через Payme или Click так не «оплатить»: только созданное для Sandbox.
            var sandbox = nameof(PaymentMethod.Sandbox);
            var topUp = await db.TopUps.FirstOrDefaultAsync(t => t.Id == topUpId && t.UserId == userId && t.Provider == sandbox, cancellationToken);
            if (topUp is null)
            {
                return Result.Failure<TopUp>(PaymentErrors.TopUpNotFound);
            }

            // Провайдер может прислать подтверждение дважды: второй раз ничего не зачисляем.
            if (!topUp.MarkSucceeded($"sandbox-{topUp.Id:N}", time.GetUtcNow()))
            {
                return Result.Success(topUp);
            }

            var external = await book.SystemAsync(AccountKind.External, topUp.Currency, cancellationToken);
            var wallet = await book.WalletAsync(userId, topUp.Currency, cancellationToken);
            var posted = Ledger.Post(
                TransactionType.TopUp,
                time.GetUtcNow(),
                orderId: null,
                referenceId: topUp.Id,
                new Leg(external, -topUp.AmountMinor),
                new Leg(wallet, topUp.AmountMinor));
            book.Record(posted.Value);

            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(topUp);
        });

        return result.IsSuccess ? Result.Success(ToResponse(result.Value, [])) : Result.Failure<TopUpResponse>(result.Error);
    }

    public async Task<Result<PayoutResponse>> RequestPayoutAsync(Guid userId, CreatePayoutRequest request, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (request.RequestId == Guid.Empty)
        {
            errors.Add("requestId", "Нужен случайный UUID запроса.");
        }

        var amount = ParseAmount(request.Amount, "amount", ToMinor(Payments.MinPayoutSums), long.MaxValue);
        if (amount.IsFailure)
        {
            return Result.Failure<PayoutResponse>(amount.Error);
        }

        var details = NormalizeRequisites(request.Requisites, errors);
        if (errors.HasErrors || details is null)
        {
            return Result.Failure<PayoutResponse>(errors.ToError());
        }

        var result = await ConflictRetry.RunAsync(db, async () =>
        {
            var existing = await db.Payouts.FirstOrDefaultAsync(p => p.UserId == userId && p.RequestId == request.RequestId, cancellationToken);
            if (existing is not null)
            {
                return Result.Success(existing);
            }

            var now = time.GetUtcNow();
            var payout = Payout.Request(userId, amount.Value, CurrencyCode, requisites.Protect(details), RequisitesProtection.Mask(details), request.RequestId, now);
            var wallet = await book.WalletAsync(userId, CurrencyCode, cancellationToken);
            var clearing = await book.SystemAsync(AccountKind.PayoutClearing, CurrencyCode, cancellationToken);
            var posted = Ledger.Post(
                TransactionType.PayoutRequest,
                now,
                orderId: null,
                referenceId: payout.Id,
                new Leg(wallet, -payout.AmountMinor),
                new Leg(clearing, payout.AmountMinor));
            if (posted.IsFailure)
            {
                return Result.Failure<Payout>(posted.Error);
            }

            db.Payouts.Add(payout);
            book.Record(posted.Value);
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(payout);
        });

        return result.IsSuccess ? Result.Success(ToResponse(result.Value)) : Result.Failure<PayoutResponse>(result.Error);
    }

    public async Task<IReadOnlyList<PayoutResponse>> PayoutsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var payouts = await db.Payouts.AsNoTracking()
            .Where(p => p.UserId == userId)
            .OrderByDescending(p => p.CreatedAt)
            .Take(100)
            .ToListAsync(cancellationToken);
        return payouts.Select(ToResponse).ToList();
    }

    internal static PayoutState StateOf(PayoutStatus status) => (PayoutState)(int)status;

    internal static PayoutResponse ToResponse(Payout payout) => new(
        payout.Id,
        MoneyDto.From(SharedKernel.Money.Create(payout.AmountMinor, Currency.FromCode(payout.Currency).Value)),
        StateOf(payout.Status),
        payout.MaskedRequisites,
        payout.RejectReason,
        payout.CreatedAt.UtcDateTime,
        payout.ProcessedAt?.UtcDateTime);

    private TopUpResponse ToResponse(TopUp topUp, IReadOnlyList<FiscalReceipt> receipts) => new(
        topUp.Id,
        MoneyDto.From(SharedKernel.Money.Create(topUp.AmountMinor, Currency.FromCode(topUp.Currency).Value)),
        (TopUpState)(int)topUp.Status,
        topUp.Provider,
        PaymentUrl(topUp),
        topUp.CreatedAt.UtcDateTime,
        receipts.FirstOrDefault(r => r.TopUpId == topUp.Id && r.Kind == FiscalReceiptKind.Sale)?.QrCodeUrl,
        receipts.FirstOrDefault(r => r.TopUpId == topUp.Id && r.Kind == FiscalReceiptKind.Refund)?.QrCodeUrl);

    /// <summary>Куда вести платить. Вернувшись, человек попадает на страницу пополнения у нас — она покажет статус.</summary>
    private string PaymentUrl(TopUp topUp)
    {
        var page = notifier.Link($"wallet/top-ups/{topUp.Id}");
        return topUp.Provider switch
        {
            nameof(PaymentMethod.Payme) when payme.Value.IsConfigured => Checkout.PaymeUrl(payme.Value, topUp, page),
            nameof(PaymentMethod.Click) when click.Value.IsConfigured => Checkout.ClickUrl(click.Value, topUp, page),
            _ => page,
        };
    }

    private async Task<IReadOnlyList<FiscalReceipt>> ReceiptsAsync(IReadOnlyList<Guid> topUpIds, CancellationToken cancellationToken) =>
        await db.FiscalReceipts.AsNoTracking()
            .Where(r => topUpIds.Contains(r.TopUpId) && r.Status == FiscalReceiptStatus.Registered)
            .ToListAsync(cancellationToken);

    private MoneyDto Money(long minor) => MoneyDto.From(SharedKernel.Money.Create(minor, Currency));

    private long ToMinor(long sums) => checked(sums * (long)Math.Pow(10, Currency.MinorUnitDigits));

    /// <summary>Сумма в валюте рынка, целыми сумами, в пределах лимитов.</summary>
    private Result<long> ParseAmount(MoneyDto? dto, string field, long min, long max)
    {
        var money = dto?.ToMoney();
        if (money is null || money.IsFailure)
        {
            return Result.Failure<long>(FieldErrors.Single(field, "Сумма — целое число в минимальных единицах, строкой."));
        }

        if (money.Value.Currency.Code != CurrencyCode)
        {
            return Result.Failure<long>(FieldErrors.Single(field, $"Валюта — {CurrencyCode}."));
        }

        var minor = money.Value.MinorUnits;
        var unit = ToMinor(1);
        if (minor % unit != 0)
        {
            return Result.Failure<long>(FieldErrors.Single(field, "Только целые суммы, без тийинов."));
        }

        if (minor < min || minor > max)
        {
            return Result.Failure<long>(FieldErrors.Single(
                field,
                max == long.MaxValue
                    ? $"Не меньше {MoneyText.Format(min, CurrencyCode)}."
                    : $"От {MoneyText.Format(min, CurrencyCode)} до {MoneyText.Format(max, CurrencyCode)}."));
        }

        return Result.Success(minor);
    }

    private static PayoutRequisites? NormalizeRequisites(PayoutRequisites? input, FieldErrors errors)
    {
        if (input is null)
        {
            errors.Add("requisites", "Укажите реквизиты счёта.");
            return null;
        }

        var recipient = input.Recipient?.Trim() ?? string.Empty;
        var bank = input.BankName?.Trim() ?? string.Empty;
        var mfo = Digits(input.Mfo);
        var account = Digits(input.AccountNumber);

        if (recipient.Length is < 3 or > 120)
        {
            errors.Add("requisites.recipient", "Получатель — как в банке, от 3 до 120 символов.");
        }

        if (bank.Length is < 2 or > 100)
        {
            errors.Add("requisites.bankName", "Название банка — от 2 до 100 символов.");
        }

        if (!FiveDigits().IsMatch(mfo))
        {
            errors.Add("requisites.mfo", "МФО — 5 цифр.");
        }

        if (!TwentyDigits().IsMatch(account))
        {
            errors.Add("requisites.accountNumber", "Расчётный счёт — 20 цифр.");
        }

        return errors.HasErrors ? null : new PayoutRequisites(recipient, bank, mfo, account);
    }

    private static string Digits(string? value) => new((value ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).ToArray());

    private static OperationKind KindOf(TransactionType type) => type switch
    {
        TransactionType.TopUp => OperationKind.TopUp,
        TransactionType.OrderHold => OperationKind.OrderPayment,
        TransactionType.OrderRefund => OperationKind.OrderRefund,
        TransactionType.OrderRelease => OperationKind.OrderIncome,
        TransactionType.PayoutRequest => OperationKind.Payout,
        TransactionType.PayoutReturned => OperationKind.PayoutReturned,
        TransactionType.TopUpRefund => OperationKind.TopUpRefund,
        TransactionType.PlatformFee => OperationKind.PlatformFee,
        _ => throw new InvalidOperationException($"Проводка {type} не касается кошелька."),
    };

    [GeneratedRegex("^[0-9]{5}$")]
    private static partial Regex FiveDigits();

    [GeneratedRegex("^[0-9]{20}$")]
    private static partial Regex TwentyDigits();
}
