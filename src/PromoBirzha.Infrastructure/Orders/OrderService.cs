using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Orders;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Payments;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.Infrastructure.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Orders;

/// <summary>
/// Заказы и эскроу. Каждый переход статуса и движение денег сохраняются одним SaveChanges — одной транзакцией базы:
/// не бывает «статус сменился, а деньги не вернулись». Конфликт версий (две вкладки, фоновая задача)
/// повторяет операцию по свежим данным.
/// </summary>
internal sealed partial class OrderService(
    AppDbContext db,
    LedgerBook book,
    Notifier notifier,
    IOptions<OrdersOptions> orders,
    IOptions<PaymentsOptions> payments,
    IOptions<MarketOptions> market,
    TimeProvider time,
    ILogger<OrderService> logger) : IOrderService
{
    private const int SweepBatch = 100;

    private MarketOptions Market => market.Value;

    public async Task<Result<OrderResponse>> CreateAsync(Guid companyUserId, CreateOrderRequest request, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (request.RequestId == Guid.Empty)
        {
            errors.Add("requestId", "Нужен случайный UUID запроса.");
        }

        if (!ProfileMapping.IsDefinedFormat(request.Format))
        {
            errors.Add("format", "Формат: post, story или video.");
        }

        var brief = request.Brief?.Trim() ?? string.Empty;
        if (brief.Length is < Order.BriefMinLength or > Order.BriefMaxLength)
        {
            errors.Add("brief", $"Опишите задачу блогеру: от {Order.BriefMinLength} до {Order.BriefMaxLength} символов.");
        }

        if (errors.HasErrors)
        {
            return Result.Failure<OrderResponse>(errors.ToError());
        }

        var created = false;
        var result = await ConflictRetry.RunAsync(db, async () =>
        {
            created = false;
            var existing = await db.Orders.FirstOrDefaultAsync(o => o.CompanyUserId == companyUserId && o.RequestId == request.RequestId, cancellationToken);
            if (existing is not null)
            {
                return Result.Success(existing);
            }

            var company = await db.CompanyProfiles.FirstOrDefaultAsync(c => c.UserId == companyUserId, cancellationToken);
            if (company is null)
            {
                return Result.Failure<Order>(OrderErrors.CompanyProfileRequired);
            }

            var profile = await db.BloggerProfiles
                .Include(p => p.Channels).ThenInclude(c => c.Prices)
                .Include(p => p.Availability)
                .FirstOrDefaultAsync(p => p.Channels.Any(c => c.Id == request.ChannelId), cancellationToken);
            var channel = profile?.FindChannel(request.ChannelId);
            if (profile is null || channel is null)
            {
                return Result.Failure<Order>(ProfileErrors.ChannelNotFound);
            }

            var format = request.Format.ToDomain();
            var price = channel.Prices.FirstOrDefault(p => p.Format == format && p.CurrencyCode == Market.Currency);
            if (price is null || !Market.AdsAllowed(channel.Platform))
            {
                return Result.Failure<Order>(OrderErrors.FormatNotSold);
            }

            var now = time.GetUtcNow();
            var bloggerToday = ProfileValidation.Today(profile.TimeZone, now);
            if (request.PublishOn <= bloggerToday || request.PublishOn > bloggerToday.AddDays(BloggerProfile.AvailabilityHorizonDays))
            {
                return Result.Failure<Order>(FieldErrors.Single("publishOn", "День выхода — не раньше завтрашнего (по времени блогера) и не дальше чем через год."));
            }

            if (!profile.IsFreeOn(request.PublishOn))
            {
                return Result.Failure<Order>(OrderErrors.DayNotFree);
            }

            var respondBy = Min(now.AddHours(orders.Value.RespondHours), StartOfDay(request.PublishOn, profile.TimeZone));
            var order = Order.Place(
                new OrderDraft(
                    request.RequestId,
                    companyUserId,
                    company.Id,
                    company.Name,
                    profile.UserId,
                    profile.Id,
                    profile.DisplayName,
                    channel.Id,
                    channel.Platform,
                    channel.Handle,
                    format,
                    price.Price,
                    price.PinHours,
                    price.KeepDays,
                    payments.Value.CommissionBasisPoints,
                    request.PublishOn,
                    brief),
                now,
                respondBy);

            var wallet = await book.WalletAsync(companyUserId, order.Currency, cancellationToken);
            var escrow = await book.EscrowAsync(order.Id, order.Currency, cancellationToken);
            var hold = Ledger.Post(
                TransactionType.OrderHold,
                now,
                order.Id,
                referenceId: null,
                new Leg(wallet, -order.PriceMinor),
                new Leg(escrow, order.PriceMinor));
            if (hold.IsFailure)
            {
                return Result.Failure<Order>(hold.Error);
            }

            db.Orders.Add(order);
            book.Record(hold.Value);
            await db.SaveChangesAsync(cancellationToken);
            created = true;
            return Result.Success(order);
        });

        if (result.IsFailure)
        {
            return Result.Failure<OrderResponse>(result.Error);
        }

        var placed = result.Value;
        if (created)
        {
            await notifier.SendAsync(
                placed.BloggerUserId,
                $"Новый заказ от {placed.CompanyName}",
                $"""
                Здравствуйте!

                {placed.CompanyName} заказывает {FormatText(placed)} на {placed.PublishOn:dd.MM.yyyy}.
                Оплата {MoneyText.Format(placed.PriceMinor, placed.Currency)} уже заморожена на платформе; вы получите
                {MoneyText.Format(placed.BloggerPayoutMinor, placed.Currency)} после выхода поста.

                Ответьте до {Local(placed.RespondBy, placed)}, иначе заказ отменится: {notifier.Link($"orders/{placed.Id}")}
                """,
                cancellationToken);
        }

        return Result.Success(ToResponse(placed));
    }

    public async Task<IReadOnlyList<OrderResponse>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        var list = await db.Orders.AsNoTracking()
            .Where(o => o.CompanyUserId == userId || o.BloggerUserId == userId)
            .OrderByDescending(o => o.CreatedAt)
            .Take(100)
            .ToListAsync(cancellationToken);
        return list.Select(ToResponse).ToList();
    }

    public async Task<Result<OrderResponse>> GetAsync(Guid userId, Guid orderId, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId && (o.CompanyUserId == userId || o.BloggerUserId == userId), cancellationToken);
        return order is null ? Result.Failure<OrderResponse>(OrderErrors.NotFound) : Result.Success(ToResponse(order));
    }

    public async Task<Result<OrderResponse>> AcceptAsync(Guid bloggerUserId, Guid orderId, CancellationToken cancellationToken)
    {
        var result = await ConflictRetry.RunAsync(db, async () =>
        {
            var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId && o.BloggerUserId == bloggerUserId, cancellationToken);
            if (order is null)
            {
                return Result.Failure<Order>(OrderErrors.NotFound);
            }

            var now = time.GetUtcNow();
            var accepted = order.Accept(now);
            if (accepted.IsFailure)
            {
                return Result.Failure<Order>(accepted.Error);
            }

            var profile = await db.BloggerProfiles.Include(p => p.Availability)
                .FirstAsync(p => p.Id == order.BloggerProfileId, cancellationToken);
            var reserved = profile.ReserveDay(order.PublishOn, now);
            if (reserved.IsFailure)
            {
                return Result.Failure<Order>(reserved.Error);
            }

            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(order);
        });

        return await AfterAsync(result, order => notifier.SendAsync(
            order.CompanyUserId,
            $"{order.BloggerName} принял заказ",
            $"""
            Здравствуйте!

            {order.BloggerName} принял заказ на {order.PublishOn:dd.MM.yyyy}: {FormatText(order)} в @{order.Handle}.
            Когда пост выйдет, блогер пришлёт ссылку, а мы попросим вас подтвердить: {notifier.Link($"orders/{order.Id}")}
            """,
            cancellationToken));
    }

    public async Task<Result<OrderResponse>> DeclineAsync(Guid bloggerUserId, Guid orderId, DeclineOrderRequest request, CancellationToken cancellationToken)
    {
        var reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length is < 3 or > Order.ReasonMaxLength)
        {
            return Result.Failure<OrderResponse>(FieldErrors.Single("reason", $"Коротко объясните заказчику причину: до {Order.ReasonMaxLength} символов."));
        }

        var result = await ConflictRetry.RunAsync(db, async () =>
        {
            var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId && o.BloggerUserId == bloggerUserId, cancellationToken);
            if (order is null)
            {
                return Result.Failure<Order>(OrderErrors.NotFound);
            }

            var now = time.GetUtcNow();
            var declined = order.Decline(reason, now);
            if (declined.IsFailure)
            {
                return Result.Failure<Order>(declined.Error);
            }

            await RefundAsync(order, now, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(order);
        });

        return await AfterAsync(result, order => notifier.SendAsync(
            order.CompanyUserId,
            $"{order.BloggerName} отказался от заказа",
            $"""
            Здравствуйте!

            {order.BloggerName} не сможет выполнить заказ на {order.PublishOn:dd.MM.yyyy}. Причина: {order.CloseReason}

            {MoneyText.Format(order.PriceMinor, order.Currency)} вернулись на ваш баланс — можно выбрать другого блогера: {notifier.Link("catalog")}
            """,
            cancellationToken));
    }

    public async Task<Result<OrderResponse>> CancelAsync(Guid companyUserId, Guid orderId, CancelOrderRequest request, CancellationToken cancellationToken)
    {
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason is { Length: > Order.ReasonMaxLength })
        {
            return Result.Failure<OrderResponse>(FieldErrors.Single("reason", $"Не длиннее {Order.ReasonMaxLength} символов."));
        }

        var result = await ConflictRetry.RunAsync(db, async () =>
        {
            var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId && o.CompanyUserId == companyUserId, cancellationToken);
            if (order is null)
            {
                return Result.Failure<Order>(OrderErrors.NotFound);
            }

            var now = time.GetUtcNow();
            var cancelled = order.Cancel(reason, await BloggerTodayAsync(order, now, cancellationToken), now);
            if (cancelled.IsFailure)
            {
                return Result.Failure<Order>(cancelled.Error);
            }

            await RefundAsync(order, now, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(order);
        });

        return await AfterAsync(result, order => notifier.SendAsync(
            order.BloggerUserId,
            $"{order.CompanyName} отменила заказ",
            $"""
            Здравствуйте!

            {order.CompanyName} отменила заказ на {order.PublishOn:dd.MM.yyyy}.{(order.CloseReason is null ? string.Empty : $" Причина: {order.CloseReason}")}
            Деньги вернулись заказчику. Подробности: {notifier.Link($"orders/{order.Id}")}
            """,
            cancellationToken));
    }

    public async Task<Result<OrderResponse>> PublishAsync(Guid bloggerUserId, Guid orderId, PublishOrderRequest request, CancellationToken cancellationToken)
    {
        var url = request.Url?.Trim() ?? string.Empty;
        var result = await ConflictRetry.RunAsync(db, async () =>
        {
            var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId && o.BloggerUserId == bloggerUserId, cancellationToken);
            if (order is null)
            {
                return Result.Failure<Order>(OrderErrors.NotFound);
            }

            if (url.Length > Order.UrlMaxLength || !PlatformRules.IsPublicationUrl(order.Platform, url))
            {
                return Result.Failure<Order>(FieldErrors.Single("url", $"Ссылка на пост в {order.Platform}: начинается с https://."));
            }

            var now = time.GetUtcNow();
            var published = order.MarkPublished(
                url,
                await BloggerTodayAsync(order, now, cancellationToken),
                TimeSpan.FromHours(orders.Value.ConfirmHours),
                now);
            if (published.IsFailure)
            {
                return Result.Failure<Order>(published.Error);
            }

            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(order);
        });

        return await AfterAsync(result, order => notifier.SendAsync(
            order.CompanyUserId,
            $"{order.BloggerName}: пост вышел, проверьте",
            $"""
            Здравствуйте!

            {order.BloggerName} опубликовал рекламу: {order.PublicationUrl}

            Проверьте пост и подтвердите заказ: {notifier.Link($"orders/{order.Id}")}
            Если не подтвердите до {Local(order.AutoCompleteAt!.Value, order)}, оплата уйдёт блогеру автоматически.
            """,
            cancellationToken));
    }

    public async Task<Result<OrderResponse>> ConfirmAsync(Guid companyUserId, Guid orderId, CancellationToken cancellationToken)
    {
        var result = await ConflictRetry.RunAsync(db, async () =>
        {
            var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId && o.CompanyUserId == companyUserId, cancellationToken);
            if (order is null)
            {
                return Result.Failure<Order>(OrderErrors.NotFound);
            }

            return await CompleteAsync(order, automatic: false, cancellationToken);
        });

        return await AfterAsync(result, order => NotifyCompletedAsync(order, cancellationToken));
    }

    public async Task<int> SweepAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var due = await db.Orders.AsNoTracking()
            .Where(o => (o.Status == OrderStatus.AwaitingBlogger && o.RespondBy <= now)
                || (o.Status == OrderStatus.Published && o.AutoCompleteAt <= now))
            .OrderBy(o => o.CreatedAt)
            .Select(o => o.Id)
            .Take(SweepBatch)
            .ToListAsync(cancellationToken);

        var processed = 0;
        foreach (var id in due)
        {
            db.ChangeTracker.Clear();
            var result = await ConflictRetry.RunAsync(db, async () =>
            {
                var order = await db.Orders.FirstAsync(o => o.Id == id, cancellationToken);
                var moment = time.GetUtcNow();
                if (order.Status == OrderStatus.Published)
                {
                    return await CompleteAsync(order, automatic: true, cancellationToken);
                }

                var expired = order.Expire(moment);
                if (expired.IsFailure)
                {
                    return Result.Failure<Order>(expired.Error);
                }

                await RefundAsync(order, moment, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                return Result.Success(order);
            });

            if (result.IsFailure)
            {
                // Заказ успели перевести вручную (принят, подтверждён) — это не ошибка.
                LogSkipped(logger, id, result.Error.Code);
                continue;
            }

            processed++;
            var closed = result.Value;
            if (closed.Status == OrderStatus.Completed)
            {
                await NotifyCompletedAsync(closed, cancellationToken);
            }
            else
            {
                await notifier.SendAsync(
                    closed.CompanyUserId,
                    $"{closed.BloggerName} не ответил на заказ",
                    $"""
                    Здравствуйте!

                    {closed.BloggerName} не ответил на заказ на {closed.PublishOn:dd.MM.yyyy} вовремя.
                    {MoneyText.Format(closed.PriceMinor, closed.Currency)} вернулись на ваш баланс: {notifier.Link("catalog")}
                    """,
                    cancellationToken);
                await notifier.SendAsync(
                    closed.BloggerUserId,
                    "Заказ отменён: не было ответа",
                    $"""
                    Здравствуйте!

                    Вы не ответили на заказ {closed.CompanyName} на {closed.PublishOn:dd.MM.yyyy}, и он отменился.
                    Чтобы не пропускать заказы, держите календарь свободных дат актуальным: {notifier.Link("blogger")}
                    """,
                    cancellationToken);
            }
        }

        return processed;
    }

    /// <summary>Эскроу → блогеру (цена минус комиссия) и платформе (комиссия).</summary>
    private async Task<Result<Order>> CompleteAsync(Order order, bool automatic, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var completed = order.Complete(now, automatic);
        if (completed.IsFailure)
        {
            return Result.Failure<Order>(completed.Error);
        }

        var escrow = await book.EscrowAsync(order.Id, order.Currency, cancellationToken);
        var blogger = await book.WalletAsync(order.BloggerUserId, order.Currency, cancellationToken);
        var legs = new List<Leg>
        {
            new(escrow, -order.PriceMinor),
            new(blogger, order.BloggerPayoutMinor),
        };
        if (order.CommissionMinor > 0)
        {
            legs.Add(new Leg(await book.SystemAsync(AccountKind.PlatformRevenue, order.Currency, cancellationToken), order.CommissionMinor));
        }

        book.Record(Ledger.Post(TransactionType.OrderRelease, now, order.Id, null, [.. legs]).Value);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(order);
    }

    /// <summary>Эскроу → обратно в кошелёк компании.</summary>
    private async Task RefundAsync(Order order, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var escrow = await book.EscrowAsync(order.Id, order.Currency, cancellationToken);
        var wallet = await book.WalletAsync(order.CompanyUserId, order.Currency, cancellationToken);
        book.Record(Ledger.Post(
            TransactionType.OrderRefund,
            now,
            order.Id,
            null,
            new Leg(escrow, -order.PriceMinor),
            new Leg(wallet, order.PriceMinor)).Value);
    }

    private Task NotifyCompletedAsync(Order order, CancellationToken cancellationToken) => notifier.SendAsync(
        order.BloggerUserId,
        "Оплата за пост пришла",
        $"""
        Здравствуйте!

        Заказ {order.CompanyName} закрыт: на ваш баланс пришло {MoneyText.Format(order.BloggerPayoutMinor, order.Currency)}
        (цена {MoneyText.Format(order.PriceMinor, order.Currency)} минус комиссия платформы).
        Вывести деньги на счёт: {notifier.Link("wallet")}
        """,
        cancellationToken);

    private async Task<Result<OrderResponse>> AfterAsync(Result<Order> result, Func<Order, Task> notify)
    {
        if (result.IsFailure)
        {
            return Result.Failure<OrderResponse>(result.Error);
        }

        await notify(result.Value);
        return Result.Success(ToResponse(result.Value));
    }

    private async Task<DateOnly> BloggerTodayAsync(Order order, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var timeZone = await db.BloggerProfiles.Where(p => p.Id == order.BloggerProfileId).Select(p => p.TimeZone).FirstOrDefaultAsync(cancellationToken);
        return ProfileValidation.Today(timeZone ?? Market.DefaultTimeZone, now);
    }

    /// <summary>Начало дня в часовом поясе блогера, в UTC: PostgreSQL хранит timestamptz только с нулевым смещением.</summary>
    private static DateTimeOffset StartOfDay(DateOnly day, string timeZoneId)
    {
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var found) ? found : TimeZoneInfo.Utc;
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a <= b ? a : b;

    private string Local(DateTimeOffset moment, Order order)
    {
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(Market.DefaultTimeZone, out var found) ? found : TimeZoneInfo.Utc;
        return TimeZoneInfo.ConvertTime(moment, zone).ToString("dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture)
            + (order.Currency == "UZS" ? " по Ташкенту" : " UTC");
    }

    private static string FormatText(Order order) => order.Format switch
    {
        AdFormat.Story => "сторис",
        AdFormat.Video => "видео",
        _ => order.Platform == Platform.Telegram ? "пост в канале" : "пост",
    };

    internal static OrderResponse ToResponse(Order order)
    {
        var currency = Currency.FromCode(order.Currency).Value;
        return new OrderResponse(
            order.Id,
            (OrderState)(int)order.Status,
            order.CompanyProfileId,
            order.CompanyName,
            order.BloggerProfileId,
            order.BloggerName,
            order.Platform.ToCode(),
            order.Handle,
            PlatformRules.ProfileUrl(order.Platform, order.Handle),
            order.Format.ToCode(),
            MoneyDto.From(Money.Create(order.PriceMinor, currency)),
            MoneyDto.From(Money.Create(order.BloggerPayoutMinor, currency)),
            order.PinHours,
            order.KeepDays,
            order.PublishOn,
            order.Brief,
            order.PublicationUrl,
            order.CloseReason,
            order.CreatedAt.UtcDateTime,
            order.RespondBy.UtcDateTime,
            order.AcceptedAt?.UtcDateTime,
            order.PublishedAt?.UtcDateTime,
            order.AutoCompleteAt?.UtcDateTime,
            order.ClosedAt?.UtcDateTime);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Сроки заказа {OrderId}: пропущен ({Code}).")]
    private static partial void LogSkipped(ILogger logger, Guid orderId, string code);
}
