using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Abstractions;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Orders;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Domain.Reviews;
using PromoBirzha.Infrastructure.Notifications;
using PromoBirzha.Infrastructure.Payments;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.Infrastructure.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Orders;

/// <summary>
/// Заказы и эскроу. Каждый переход статуса, движение денег и уведомления сторонам (outbox) сохраняются одним
/// SaveChanges — одной транзакцией базы: не бывает «статус сменился, а деньги не вернулись» или «заказ принят,
/// а уведомление потерялось». Конфликт версий (две вкладки, фоновая задача) повторяет операцию по свежим данным.
/// </summary>
internal sealed partial class OrderService(
    AppDbContext db,
    LedgerBook book,
    Notifier notifier,
    Application.Audit.IAuditLog audit,
    IOptions<OrdersOptions> orders,
    IOptions<PaymentsOptions> payments,
    IOptions<MarketOptions> market,
    TimeProvider time,
    IOrderRealtime realtime,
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

            // Сбор вырос после того, как блогер указал наличную часть, — через сайт его уже не покрыть.
            var fee = payments.Value.PlatformFeeMinor(Market.GetCurrency());
            if (price.OnlineMinor < fee)
            {
                return Result.Failure<Order>(OrderErrors.CashPartTooLarge);
            }

            var now = time.GetUtcNow();
            var bloggerToday = ProfileValidation.Today(Market.DefaultTimeZone, now);
            if (request.PublishOn <= bloggerToday || request.PublishOn > bloggerToday.AddDays(BloggerProfile.AvailabilityHorizonDays))
            {
                return Result.Failure<Order>(FieldErrors.Single("publishOn", "День выхода — не раньше завтрашнего (по Ташкенту) и не дальше чем через год."));
            }

            if (!profile.IsFreeOn(request.PublishOn))
            {
                return Result.Failure<Order>(OrderErrors.DayNotFree);
            }

            var respondBy = Min(now.AddHours(orders.Value.RespondHours), StartOfDay(request.PublishOn, Market.DefaultTimeZone));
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
                    price.CashMinor ?? 0,
                    price.PinHours,
                    price.KeepDays,
                    fee,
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
                new Leg(wallet, -order.OnlineMinor),
                new Leg(escrow, order.OnlineMinor));
            if (hold.IsFailure)
            {
                return Result.Failure<Order>(hold.Error);
            }

            db.Orders.Add(order);
            book.Record(hold.Value);
            await notifier.StageAsync(
                order.BloggerUserId,
                NotificationCategory.Orders,
                $"Новый заказ от {order.CompanyName}",
                $"{FormatText(order)} на {order.PublishOn:dd.MM.yyyy}, {MoneyText.Format(order.PriceMinor, order.Currency)}{CashNote(order)}. Ответьте до {Local(order.RespondBy, order)}.",
                $"orders/{order.Id}",
                $"""
                Здравствуйте!

                {order.CompanyName} заказывает {FormatText(order)} на {order.PublishOn:dd.MM.yyyy}.
                Цена — {MoneyText.Format(order.PriceMinor, order.Currency)}{CashNote(order)}.
                Через сайт {MoneyText.Format(order.OnlineMinor, order.Currency)} уже заморожены на платформе и придут на ваш баланс
                после выхода поста; сбор платформы ({MoneyText.Format(order.PlatformFeeMinor, order.Currency)}) спишется с баланса.

                Ответьте до {Local(order.RespondBy, order)}, иначе заказ отменится: {notifier.Link($"orders/{order.Id}")}
                """,
                order.Id,
                cancellationToken);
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
            await realtime.OrderChangedAsync(placed.Id, placed.CompanyUserId, placed.BloggerUserId, cancellationToken);
        }

        return Result.Success(await RespondAsync(placed, companyUserId, cancellationToken));
    }

    public async Task<IReadOnlyList<OrderResponse>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        var list = await db.Orders.AsNoTracking()
            .Where(o => o.CompanyUserId == userId || o.BloggerUserId == userId)
            .OrderByDescending(o => o.CreatedAt)
            .Take(100)
            .ToListAsync(cancellationToken);
        var views = await ViewsAsync(userId, list, cancellationToken);
        return list.Select(o => ToResponse(o, views[o.Id])).ToList();
    }

    public async Task<Result<OrderResponse>> GetAsync(Guid userId, Guid orderId, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId && (o.CompanyUserId == userId || o.BloggerUserId == userId), cancellationToken);
        return order is null
            ? Result.Failure<OrderResponse>(OrderErrors.NotFound)
            : Result.Success(await RespondAsync(order, userId, cancellationToken));
    }

    public async Task<Result<OrderResponse>> AcceptAsync(Guid bloggerUserId, Guid orderId, CancellationToken cancellationToken)
    {
        var result = await TransitionAsync(async () =>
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

            return Result.Success(order);
        },
        order => notifier.StageAsync(
            order.CompanyUserId,
            NotificationCategory.Orders,
            $"@{order.Handle} принял заказ",
            $"@{order.Handle} выйдет с рекламой {order.PublishOn:dd.MM.yyyy}. Когда пост выйдет, попросим вас его проверить.",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            @{order.Handle} принял заказ на {order.PublishOn:dd.MM.yyyy}: {FormatText(order)}.
            Когда пост выйдет, блогер пришлёт ссылку, а мы попросим вас подтвердить: {notifier.Link($"orders/{order.Id}")}
            """,
            order.Id,
            cancellationToken),
        cancellationToken);

        return await AfterAsync(result, bloggerUserId, cancellationToken);
    }

    public async Task<Result<OrderResponse>> DeclineAsync(Guid bloggerUserId, Guid orderId, DeclineOrderRequest request, CancellationToken cancellationToken)
    {
        var reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length is < 3 or > Order.ReasonMaxLength)
        {
            return Result.Failure<OrderResponse>(FieldErrors.Single("reason", $"Коротко объясните заказчику причину: до {Order.ReasonMaxLength} символов."));
        }

        var result = await TransitionAsync(async () =>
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
            return Result.Success(order);
        },
        order => notifier.StageAsync(
            order.CompanyUserId,
            NotificationCategory.Orders,
            $"@{order.Handle} отказался от заказа",
            $"Причина: {order.CloseReason} Деньги вернулись на баланс.",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            @{order.Handle} не сможет выполнить заказ на {order.PublishOn:dd.MM.yyyy}. Причина: {order.CloseReason}

            {MoneyText.Format(order.OnlineMinor, order.Currency)} вернулись на ваш баланс — можно выбрать другого блогера: {notifier.Link("catalog")}
            """,
            order.Id,
            cancellationToken),
        cancellationToken);

        return await AfterAsync(result, bloggerUserId, cancellationToken);
    }

    public async Task<Result<OrderResponse>> CancelAsync(Guid companyUserId, Guid orderId, CancelOrderRequest request, CancellationToken cancellationToken)
    {
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason is { Length: > Order.ReasonMaxLength })
        {
            return Result.Failure<OrderResponse>(FieldErrors.Single("reason", $"Не длиннее {Order.ReasonMaxLength} символов."));
        }

        var result = await TransitionAsync(async () =>
        {
            var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId && o.CompanyUserId == companyUserId, cancellationToken);
            if (order is null)
            {
                return Result.Failure<Order>(OrderErrors.NotFound);
            }

            var now = time.GetUtcNow();
            var cancelled = order.Cancel(reason, PlatformToday(now), now);
            if (cancelled.IsFailure)
            {
                return Result.Failure<Order>(cancelled.Error);
            }

            await RefundAsync(order, now, cancellationToken);
            return Result.Success(order);
        },
        order => notifier.StageAsync(
            order.BloggerUserId,
            NotificationCategory.Orders,
            $"{order.CompanyName} отменила заказ",
            $"Заказ на {order.PublishOn:dd.MM.yyyy} отменён, деньги вернулись заказчику.",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            {order.CompanyName} отменила заказ на {order.PublishOn:dd.MM.yyyy}.{(order.CloseReason is null ? string.Empty : $" Причина: {order.CloseReason}")}
            Деньги вернулись заказчику. Подробности: {notifier.Link($"orders/{order.Id}")}
            """,
            order.Id,
            cancellationToken),
        cancellationToken);

        return await AfterAsync(result, companyUserId, cancellationToken);
    }

    public async Task<Result<OrderResponse>> PublishAsync(Guid bloggerUserId, Guid orderId, PublishOrderRequest request, CancellationToken cancellationToken)
    {
        var url = request.Url?.Trim() ?? string.Empty;
        var result = await TransitionAsync(async () =>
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
                PlatformToday(now),
                TimeSpan.FromHours(orders.Value.ConfirmHours),
                now);
            if (published.IsFailure)
            {
                return Result.Failure<Order>(published.Error);
            }

            return Result.Success(order);
        },
        order => notifier.StageAsync(
            order.CompanyUserId,
            NotificationCategory.Orders,
            $"@{order.Handle}: пост вышел, проверьте",
            $"Проверьте пост и подтвердите до {Local(order.AutoCompleteAt!.Value, order)} — иначе оплата уйдёт автоматически.",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            @{order.Handle} опубликовал рекламу: {order.PublicationUrl}

            Проверьте пост и подтвердите заказ: {notifier.Link($"orders/{order.Id}")}
            Если не подтвердите до {Local(order.AutoCompleteAt!.Value, order)}, оплата уйдёт блогеру автоматически.
            """,
            order.Id,
            cancellationToken),
        cancellationToken);

        return await AfterAsync(result, bloggerUserId, cancellationToken);
    }

    public async Task<Result<OrderResponse>> ConfirmAsync(Guid companyUserId, Guid orderId, CancellationToken cancellationToken)
    {
        var result = await TransitionAsync(
            async () =>
            {
                var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId && o.CompanyUserId == companyUserId, cancellationToken);
                if (order is null)
                {
                    return Result.Failure<Order>(OrderErrors.NotFound);
                }

                return await CompleteAsync(order, automatic: false, cancellationToken);
            },
            order => StageCompletedAsync(order, cancellationToken),
            cancellationToken);

        return await AfterAsync(result, companyUserId, cancellationToken);
    }

    public async Task<Result<OrderResponse>> GetForStaffAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        return order is null ? Result.Failure<OrderResponse>(OrderErrors.NotFound) : Result.Success(ToResponse(order, OrderView.Staff));
    }

    public async Task<Result<OrderResponse>> OpenDisputeAsync(Guid companyUserId, Guid orderId, OpenDisputeRequest request, CancellationToken cancellationToken)
    {
        var reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length is < 10 or > Order.ReasonMaxLength * 3)
        {
            return Result.Failure<OrderResponse>(FieldErrors.Single("reason", $"Опишите, что не так с постом: от 10 до {Order.ReasonMaxLength * 3} символов."));
        }

        var result = await TransitionAsync(async () =>
        {
            var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId && o.CompanyUserId == companyUserId, cancellationToken);
            if (order is null)
            {
                return Result.Failure<Order>(OrderErrors.NotFound);
            }

            var opened = order.OpenDispute(reason, time.GetUtcNow());
            if (opened.IsFailure)
            {
                return Result.Failure<Order>(opened.Error);
            }

            return Result.Success(order);
        },
        order => notifier.StageAsync(
            order.BloggerUserId,
            NotificationCategory.Orders,
            $"{order.CompanyName} оспорила пост",
            $"Оплата заморожена до решения модератора. Ответьте в переписке заказа.",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            {order.CompanyName} не подтвердила пост по заказу на {order.PublishOn:dd.MM.yyyy}. Что не так, по словам заказчика:
            {order.DisputeReason}

            Оплата заморожена до решения модератора. Ответьте в переписке заказа — модератор её прочитает: {notifier.Link($"orders/{order.Id}")}
            """,
            order.Id,
            cancellationToken),
        cancellationToken);

        return await AfterAsync(result, companyUserId, cancellationToken);
    }

    public async Task<IReadOnlyList<OrderResponse>> DisputesAsync(CancellationToken cancellationToken)
    {
        var list = await db.Orders.AsNoTracking()
            .Where(o => o.Status == OrderStatus.Disputed)
            .OrderBy(o => o.DisputedAt)
            .Take(200)
            .ToListAsync(cancellationToken);
        return list.Select(o => ToResponse(o, OrderView.Staff)).ToList();
    }

    public async Task<Result<OrderResponse>> ResolveDisputeAsync(Guid staffId, Guid orderId, ResolveDisputeRequest request, CancellationToken cancellationToken)
    {
        var comment = request.Comment?.Trim() ?? string.Empty;
        if (comment.Length is < 10 or > 1000)
        {
            return Result.Failure<OrderResponse>(FieldErrors.Single("comment", "Объясните решение обеим сторонам: от 10 до 1000 символов."));
        }

        if (!Enum.IsDefined(request.Decision))
        {
            return Result.Failure<OrderResponse>(FieldErrors.Single("decision", "Решение: blogger или company."));
        }

        var forBlogger = request.Decision == DisputeDecision.Blogger;
        var result = await ConflictRetry.RunAsync(db, async () =>
        {
            var disputed = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
            if (disputed is null)
            {
                return Result.Failure<Order>(OrderErrors.NotFound);
            }

            var now = time.GetUtcNow();
            var resolved = disputed.Resolve(forBlogger, comment, staffId, now);
            if (resolved.IsFailure)
            {
                return Result.Failure<Order>(resolved.Error);
            }

            if (forBlogger)
            {
                await ReleaseAsync(disputed, now, cancellationToken);
            }
            else
            {
                await RefundAsync(disputed, now, cancellationToken);
            }

            var outcome = forBlogger
                ? $"Оплата через сайт {MoneyText.Format(disputed.OnlineMinor, disputed.Currency)} ушла блогеру."
                : $"{MoneyText.Format(disputed.OnlineMinor, disputed.Currency)} вернулись заказчику.";
            foreach (var userId in new[] { disputed.CompanyUserId, disputed.BloggerUserId })
            {
                await notifier.StageAsync(
                    userId,
                    NotificationCategory.Orders,
                    "Спор по заказу решён",
                    $"{outcome} Комментарий модератора: {disputed.Resolution}",
                    $"orders/{disputed.Id}",
                    $"""
                    Здравствуйте!

                    Модератор рассмотрел спор по заказу на {disputed.PublishOn:dd.MM.yyyy}. {outcome}
                    Комментарий модератора: {disputed.Resolution}

                    Подробности: {notifier.Link($"orders/{disputed.Id}")}
                    """,
                    disputed.Id,
                    cancellationToken);
            }

            audit.Record(
                Domain.Audit.AuditActions.DisputeResolved,
                "order",
                disputed.Id,
                $"{(forBlogger ? "Оплата блогеру" : "Возврат компании")}. {comment}");
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(disputed);
        });

        if (result.IsFailure)
        {
            return Result.Failure<OrderResponse>(result.Error);
        }

        var order = result.Value;
        await realtime.OrderChangedAsync(order.Id, order.CompanyUserId, order.BloggerUserId, cancellationToken);
        return Result.Success(ToResponse(order, OrderView.Staff));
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
                    var completed = await CompleteAsync(order, automatic: true, cancellationToken);
                    if (completed.IsFailure)
                    {
                        return completed;
                    }

                    await StageCompletedAsync(order, cancellationToken);
                    await db.SaveChangesAsync(cancellationToken);
                    return completed;
                }

                var expired = order.Expire(moment);
                if (expired.IsFailure)
                {
                    return Result.Failure<Order>(expired.Error);
                }

                await RefundAsync(order, moment, cancellationToken);
                await StageExpiredAsync(order, cancellationToken);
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
            await realtime.OrderChangedAsync(closed.Id, closed.CompanyUserId, closed.BloggerUserId, cancellationToken);
        }

        return processed;
    }

    /// <summary>Компания подтвердила пост или истёк срок проверки: переход и выплата блогеру. Сохраняет вызывающий — вместе с уведомлением.</summary>
    private async Task<Result<Order>> CompleteAsync(Order order, bool automatic, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var completed = order.Complete(now, automatic);
        if (completed.IsFailure)
        {
            return Result.Failure<Order>(completed.Error);
        }

        await ReleaseAsync(order, now, cancellationToken);
        return Result.Success(order);
    }

    /// <summary>
    /// Эскроу → кошелёк блогера (вся часть через сайт; у старых заказов — минус процентная комиссия),
    /// затем отдельной проводкой фиксированный сбор с баланса блогера платформе (ADR 0021).
    /// Сбор не больше части через сайт (проверено при заказе), поэтому баланса всегда хватает.
    /// </summary>
    private async Task ReleaseAsync(Order order, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var escrow = await book.EscrowAsync(order.Id, order.Currency, cancellationToken);
        var blogger = await book.WalletAsync(order.BloggerUserId, order.Currency, cancellationToken);
        var revenue = order.CommissionMinor > 0 || order.PlatformFeeMinor > 0
            ? await book.SystemAsync(AccountKind.PlatformRevenue, order.Currency, cancellationToken)
            : null;
        var legs = new List<Leg>
        {
            new(escrow, -order.OnlineMinor),
            new(blogger, order.OnlineMinor - order.CommissionMinor),
        };
        if (order.CommissionMinor > 0)
        {
            legs.Add(new Leg(revenue!, order.CommissionMinor));
        }

        book.Record(Ledger.Post(TransactionType.OrderRelease, now, order.Id, null, [.. legs]).Value);

        if (order.PlatformFeeMinor > 0)
        {
            book.Record(Ledger.Post(
                TransactionType.PlatformFee,
                now,
                order.Id,
                null,
                new Leg(blogger, -order.PlatformFeeMinor),
                new Leg(revenue!, order.PlatformFeeMinor)).Value);
        }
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
            new Leg(escrow, -order.OnlineMinor),
            new Leg(wallet, order.OnlineMinor)).Value);
    }

    private Task StageCompletedAsync(Order order, CancellationToken cancellationToken) => notifier.StageAsync(
        order.BloggerUserId,
        NotificationCategory.Money,
        "Оплата за пост пришла",
        $"{MoneyText.Format(order.BloggerPayoutMinor, order.Currency)} за заказ {order.CompanyName} — на вашем балансе.",
        "wallet",
        $"""
        Здравствуйте!

        Заказ {order.CompanyName} закрыт: на ваш баланс пришло {MoneyText.Format(order.BloggerPayoutMinor, order.Currency)}
        ({MoneyText.Format(order.OnlineMinor, order.Currency)} через сайт минус сбор платформы {MoneyText.Format(order.PlatformFeeMinor + order.CommissionMinor, order.Currency)}).{CashNote(order)}
        Вывести деньги на счёт: {notifier.Link("wallet")}
        """,
        order.Id,
        cancellationToken);

    /// <summary>Блогер не ответил вовремя: обеим сторонам.</summary>
    private async Task StageExpiredAsync(Order order, CancellationToken cancellationToken)
    {
        await notifier.StageAsync(
            order.CompanyUserId,
            NotificationCategory.Orders,
            $"@{order.Handle} не ответил на заказ",
            $"{MoneyText.Format(order.OnlineMinor, order.Currency)} вернулись на баланс — можно выбрать другого блогера.",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            @{order.Handle} не ответил на заказ на {order.PublishOn:dd.MM.yyyy} вовремя.
            {MoneyText.Format(order.OnlineMinor, order.Currency)} вернулись на ваш баланс: {notifier.Link("catalog")}
            """,
            order.Id,
            cancellationToken);
        await notifier.StageAsync(
            order.BloggerUserId,
            NotificationCategory.Orders,
            "Заказ отменён: не было ответа",
            $"Вы не ответили на заказ {order.CompanyName} на {order.PublishOn:dd.MM.yyyy}. Держите календарь свободных дат актуальным.",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            Вы не ответили на заказ {order.CompanyName} на {order.PublishOn:dd.MM.yyyy}, и он отменился.
            Чтобы не пропускать заказы, держите календарь свободных дат актуальным: {notifier.Link("blogger")}
            """,
            order.Id,
            cancellationToken);
    }

    /// <summary>Изменение и уведомление сторонам — одним SaveChanges; конфликт версий повторяет всё по свежим данным.</summary>
    private Task<Result<Order>> TransitionAsync(Func<Task<Result<Order>>> change, Func<Order, Task> stage, CancellationToken cancellationToken) =>
        ConflictRetry.RunAsync(db, async () =>
        {
            var changed = await change();
            if (changed.IsFailure)
            {
                return changed;
            }

            await stage(changed.Value);
            await db.SaveChangesAsync(cancellationToken);
            return changed;
        });

    private async Task<Result<OrderResponse>> AfterAsync(Result<Order> result, Guid viewerId, CancellationToken cancellationToken)
    {
        if (result.IsFailure)
        {
            return Result.Failure<OrderResponse>(result.Error);
        }

        var order = result.Value;
        await realtime.OrderChangedAsync(order.Id, order.CompanyUserId, order.BloggerUserId, cancellationToken);
        return Result.Success(await RespondAsync(order, viewerId, cancellationToken));
    }

    /// <summary>Что зависит от того, кто смотрит: непрочитанные сообщения и можно ли оставить отзыв.</summary>
    /// <param name="CompanyLogoUrl">Логотип заказчика — блогер видит, от кого заказ; у сотрудников не показываем.</param>
    internal sealed record OrderView(int UnreadMessages, bool CanReview, bool ReviewedByMe, string? CompanyLogoUrl = null)
    {
        public static readonly OrderView Staff = new(0, false, false);
    }

    private async Task<OrderResponse> RespondAsync(Order order, Guid viewerId, CancellationToken cancellationToken) =>
        ToResponse(order, (await ViewsAsync(viewerId, [order], cancellationToken))[order.Id]);

    private async Task<Dictionary<Guid, OrderView>> ViewsAsync(Guid viewerId, IReadOnlyCollection<Order> list, CancellationToken cancellationToken)
    {
        var ids = list.Select(o => o.Id).ToList();
        var marks = await db.OrderReadMarks.AsNoTracking()
            .Where(m => m.UserId == viewerId && ids.Contains(m.OrderId))
            .ToDictionaryAsync(m => m.OrderId, m => m.ReadAt, cancellationToken);
        var incoming = await db.OrderMessages.AsNoTracking()
            .Where(m => ids.Contains(m.OrderId) && m.AuthorUserId != viewerId)
            .Select(m => new { m.OrderId, m.CreatedAt })
            .ToListAsync(cancellationToken);
        var reviewed = (await db.Reviews.AsNoTracking()
            .Where(r => ids.Contains(r.OrderId) && r.AuthorUserId == viewerId)
            .Select(r => r.OrderId)
            .ToListAsync(cancellationToken)).ToHashSet();
        var companyIds = list.Select(o => o.CompanyProfileId).Distinct().ToList();
        var logos = await db.CompanyProfiles.AsNoTracking()
            .Where(p => companyIds.Contains(p.Id) && p.LogoFileId != null)
            .ToDictionaryAsync(p => p.Id, p => p.LogoFileId, cancellationToken);

        var now = time.GetUtcNow();
        return list.ToDictionary(o => o.Id, o =>
        {
            var readAt = marks.TryGetValue(o.Id, out var mark) ? mark : DateTimeOffset.MinValue;
            var unread = incoming.Count(m => m.OrderId == o.Id && m.CreatedAt > readAt);
            var mine = reviewed.Contains(o.Id);
            var canReview = !mine
                && o.Status == OrderStatus.Completed
                && o.ClosedAt is { } closed && now <= closed.AddDays(Review.WindowDays);
            var logo = logos.TryGetValue(o.CompanyProfileId, out var logoId) ? ProfileMapping.MediaUrl(logoId) : null;
            return new OrderView(unread, canReview, mine, logo);
        });
    }

    /// <summary>«Сегодня» по Ташкенту: время у всех одно, свой часовой пояс никто не настраивает (ADR 0020).</summary>
    private DateOnly PlatformToday(DateTimeOffset now) => ProfileValidation.Today(Market.DefaultTimeZone, now);

    /// <summary>Начало дня по времени платформы, в UTC: PostgreSQL хранит timestamptz только с нулевым смещением.</summary>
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

    /// <summary>« (из них 4 000 000 сум наличными, вне платформы)» или пусто.</summary>
    private static string CashNote(Order order) => order.CashMinor > 0
        ? $" (из них {MoneyText.Format(order.CashMinor, order.Currency)} наличными, вне платформы)"
        : string.Empty;

    private static string FormatText(Order order) => order.Format switch
    {
        AdFormat.Story => "сторис",
        AdFormat.Video => "видео",
        _ => order.Platform == Platform.Telegram ? "пост в канале" : "пост",
    };

    internal static OrderResponse ToResponse(Order order, OrderView view)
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
            order.ClosedAt?.UtcDateTime,
            order.DisputeReason,
            order.Resolution,
            view.UnreadMessages,
            view.CanReview,
            view.ReviewedByMe,
            view.CompanyLogoUrl,
            order.CashMinor > 0 ? MoneyDto.From(Money.Create(order.CashMinor, currency)) : null,
            MoneyDto.From(Money.Create(order.OnlineMinor, currency)),
            MoneyDto.From(Money.Create(order.PlatformFeeMinor + order.CommissionMinor, currency)));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Сроки заказа {OrderId}: пропущен ({Code}).")]
    private static partial void LogSkipped(ILogger logger, Guid orderId, string code);
}
