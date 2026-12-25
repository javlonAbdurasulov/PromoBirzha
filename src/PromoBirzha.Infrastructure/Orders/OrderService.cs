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

    /// <summary>Закрытые «день занят» заявки текущей операции: после сохранения им тоже уходит событие в реальном времени.</summary>
    private readonly List<Order> rivalsClosed = [];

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

        var topic = request.Topic?.Trim() ?? string.Empty;
        if (topic.Length is < Order.TopicMinLength or > Order.TopicMaxLength)
        {
            errors.Add("topic", $"Коротко напишите, что рекламируете: от {Order.TopicMinLength} до {Order.TopicMaxLength} символов.");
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

            // Заказчик — компания или блогер, который рекламирует свой канал у других (ADR 0023).
            var customer = await CustomerAsync(companyUserId, cancellationToken);
            if (customer is null)
            {
                return Result.Failure<Order>(OrderErrors.CompanyProfileRequired);
            }

            if (string.IsNullOrEmpty(customer.Phone))
            {
                return Result.Failure<Order>(OrderErrors.CompanyPhoneRequired);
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

            if (profile.UserId == companyUserId)
            {
                return Result.Failure<Order>(OrderErrors.OwnChannel);
            }

            var format = request.Format.ToDomain();
            var price = channel.Prices.FirstOrDefault(p => p.Format == format && p.CurrencyCode == Market.Currency);
            if (price is null || !Market.AdsAllowed(channel.Platform))
            {
                return Result.Failure<Order>(OrderErrors.FormatNotSold);
            }

            var fee = payments.Value.PlatformFeeMinor(Market.GetCurrency());
            // Персональная цена этого заказчика (ADR 0045) — если она ниже прайса. Наличной части в ней нет.
            var personal = await db.PersonalPrices.AsNoTracking()
                .FirstOrDefaultAsync(p => p.CustomerUserId == companyUserId && p.ChannelId == channel.Id && p.Format == format, cancellationToken);
            var own = personal is not null && personal.Applies(price, fee) ? personal : null;

            var now = time.GetUtcNow();
            var bloggerToday = ProfileValidation.Today(Market.DefaultTimeZone, now);
            // Можно и на сегодня, если блогер отметил день свободным: время выхода стороны обговорят сами (решение владельца 13.12).
            if (request.PublishOn < bloggerToday || request.PublishOn > bloggerToday.AddDays(BloggerProfile.AvailabilityHorizonDays))
            {
                return Result.Failure<Order>(FieldErrors.Single("publishOn", "День выхода — не раньше сегодняшнего (по Ташкенту) и не дальше чем через год."));
            }

            // Сбор вырос после того, как блогер указал наличную часть, — через сайт его уже не покрыть.
            if (own is null && price.OnlineMinor < fee)
            {
                return Result.Failure<Order>(OrderErrors.CashPartTooLarge);
            }

            var slot = await SlotAsync(profile, channel.Id, format, request.PublishOn, ownTerms: false, cancellationToken);
            if (slot.IsFailure)
            {
                return Result.Failure<Order>(slot.Error);
            }

            var respondBy = Min(now.AddHours(orders.Value.RespondHours), DecideBy(request.PublishOn, now));
            var order = Order.Place(
                new OrderDraft(
                    request.RequestId,
                    companyUserId,
                    customer.ProfileId,
                    customer.Name,
                    profile.UserId,
                    profile.Id,
                    profile.DisplayName,
                    channel.Id,
                    channel.Platform,
                    channel.Handle,
                    format,
                    own?.Price ?? price.Price,
                    own is null ? price.CashMinor ?? 0 : 0,
                    price.PinHours,
                    price.KeepDays,
                    fee,
                    request.PublishOn,
                    brief,
                    topic,
                    customer.Phone,
                    customer.IsBlogger),
                now,
                respondBy);

            // Заявка без денег (ADR 0022): деньги замораживаются, когда блогер примет её.
            db.Orders.Add(order);
            await notifier.StageAsync(
                order.BloggerUserId,
                NotificationCategory.Orders,
                $"Новая заявка: {order.CompanyName}",
                $"{Capital(FormatText(order))} на {Day(order.PublishOn)} за {MoneyText.Format(order.PriceMinor, order.Currency)}{CashNote(order)}{(own is null ? string.Empty : " — ваша персональная цена")}. Рекламируют: {order.Topic}. Примите или откажитесь до {Local(order.RespondBy, order)}.",
                $"orders/{order.Id}",
                $"""
                Здравствуйте!

                {order.CompanyName} хочет {FormatText(order)} на {Day(order.PublishOn)}. Что рекламируют: {order.Topic}.
                Цена — {MoneyText.Format(order.PriceMinor, order.Currency)}{CashNote(order)}.

                Посмотрите задачу и решите, подходит ли она вам. Если примете, деньги заказчика заморозятся на платформе
                и придут на ваш баланс после выхода поста. Ответьте до {Local(order.RespondBy, order)}: {notifier.Link($"orders/{order.Id}")}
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

    /// <summary>
    /// Мои заказы: все открытые и последние <see cref="ClosedShown"/> закрытых. Раньше брались последние 100 любых —
    /// у блогера с длинной историей старый, но ещё открытый заказ мог пропасть из списка.
    /// </summary>
    /// <remarks>
    /// Открытые ищутся частичными индексами <c>ix_orders_open_company</c> и <c>ix_orders_open_blogger</c>: сколько бы
    /// закрытых заказов ни накопилось, запрос читает только открытые. Статусы записаны константами, а не списком-параметром,
    /// иначе PostgreSQL не узнает в условии фильтр индекса.
    /// </remarks>
    public async Task<IReadOnlyList<OrderResponse>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        var mine = db.Orders.AsNoTracking().Where(o => o.CompanyUserId == userId || o.BloggerUserId == userId);
        var open = await mine
            .Where(o => o.Status == OrderStatus.AwaitingBlogger || o.Status == OrderStatus.AwaitingPayment
                || o.Status == OrderStatus.Accepted || o.Status == OrderStatus.Published || o.Status == OrderStatus.Disputed)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync(cancellationToken);
        var closed = await mine
            .Where(o => o.Status == OrderStatus.Completed || o.Status == OrderStatus.Declined || o.Status == OrderStatus.Cancelled
                || o.Status == OrderStatus.Expired || o.Status == OrderStatus.Refunded)
            .OrderByDescending(o => o.CreatedAt)
            .Take(ClosedShown)
            .ToListAsync(cancellationToken);

        List<Order> list = [.. open, .. closed];
        var views = await ViewsAsync(userId, list, cancellationToken);
        return list.Select(o => ToResponse(o, views[o.Id])).ToList();
    }

    /// <summary>Сколько последних закрытых заказов отдаёт список (открытые — все).</summary>
    public const int ClosedShown = 50;

    public async Task<Result<OrderResponse>> GetAsync(Guid userId, Guid orderId, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId && (o.CompanyUserId == userId || o.BloggerUserId == userId), cancellationToken);
        return order is null
            ? Result.Failure<OrderResponse>(OrderErrors.NotFound)
            : Result.Success(await RespondAsync(order, userId, cancellationToken));
    }

    /// <summary>
    /// Блогер принимает заявку (ADR 0022). Хватает денег у компании — они замораживаются, день занимается, другие заявки
    /// на этот день закрываются. Не хватает — заявка ждёт оплаты до <c>PayBy</c>; таких на день не больше трёх.
    /// </summary>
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
            if (order.Status != OrderStatus.AwaitingBlogger)
            {
                return Result.Failure<Order>(OrderErrors.WrongStatus);
            }

            if (now >= order.RespondBy)
            {
                return Result.Failure<Order>(OrderErrors.ResponseTimeOver);
            }

            var profile = await LoadBloggerAsync(order.BloggerProfileId, cancellationToken);
            var slot = await SlotAsync(profile, order.ChannelId, order.Format, order.PublishOn, order.HasOwnTerms, cancellationToken);
            if (slot.IsFailure)
            {
                return Result.Failure<Order>(slot.Error);
            }

            // Заказ до ADR 0022: деньги уже в эскроу.
            if (!order.PaymentDue)
            {
                return await TakeDayAsync(order, profile, slot.Value, now, () => order.Accept(now), cancellationToken);
            }

            var hold = await HoldAsync(order, now, cancellationToken);
            if (hold.IsSuccess)
            {
                return await TakeDayAsync(order, profile, slot.Value, now, () => order.Accept(now), cancellationToken);
            }

            if (hold.Error != PaymentErrors.InsufficientFunds)
            {
                return Result.Failure<Order>(hold.Error);
            }

            var unpaid = await db.Orders.CountAsync(
                o => o.ChannelId == order.ChannelId && o.Format == order.Format && o.PublishOn == order.PublishOn
                    && o.Status == OrderStatus.AwaitingPayment,
                cancellationToken);
            if (unpaid >= Order.MaxUnpaidPerDay)
            {
                return Result.Failure<Order>(OrderErrors.TooManyUnpaid);
            }

            var payBy = Min(now.AddHours(orders.Value.PayHours), DecideBy(order.PublishOn, now));
            var waiting = order.AcceptAwaitingPayment(now, payBy);
            return waiting.IsFailure ? Result.Failure<Order>(waiting.Error) : Result.Success(order);
        },
        order => order.Status == OrderStatus.AwaitingPayment
            ? notifier.StageAsync(
                order.CompanyUserId,
                NotificationCategory.Orders,
                $"@{order.Handle} принял заявку — оплатите",
                $"На балансе не хватает {MoneyText.Format(order.OnlineMinor, order.Currency)}. Пополните и оплатите до {Local(order.PayBy!.Value, order)}, пока день не занял другой заказ.",
                $"orders/{order.Id}",
                $"""
                Здравствуйте!

                @{order.Handle} готов выйти с рекламой {Day(order.PublishOn)}: {FormatText(order)}.
                Чтобы закрепить день, оплатите {MoneyText.Format(order.OnlineMinor, order.Currency)} до {Local(order.PayBy!.Value, order)}:
                на балансе сейчас не хватает денег. Пополнить и оплатить: {notifier.Link($"orders/{order.Id}")}

                Пока заявка не оплачена, день может занять другой заказчик.
                """,
                order.Id,
                cancellationToken)
            : StageAcceptedAsync(order, cancellationToken),
        cancellationToken);

        return await AfterAsync(result, bloggerUserId, cancellationToken);
    }

    /// <summary>Компания оплачивает принятую заявку: деньги замораживаются, день занимается.</summary>
    public async Task<Result<OrderResponse>> PayAsync(Guid companyUserId, Guid orderId, CancellationToken cancellationToken)
    {
        var result = await TransitionAsync(
            async () =>
            {
                var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId && o.CompanyUserId == companyUserId, cancellationToken);
                if (order is null)
                {
                    return Result.Failure<Order>(OrderErrors.NotFound);
                }

                var now = time.GetUtcNow();
                if (order.Status != OrderStatus.AwaitingPayment)
                {
                    return Result.Failure<Order>(OrderErrors.WrongStatus);
                }

                if (order.PayBy is { } deadline && now >= deadline)
                {
                    return Result.Failure<Order>(OrderErrors.PaymentTimeOver);
                }

                var profile = await LoadBloggerAsync(order.BloggerProfileId, cancellationToken);
                var slot = await SlotAsync(profile, order.ChannelId, order.Format, order.PublishOn, order.HasOwnTerms, cancellationToken);
                if (slot.IsFailure)
                {
                    return Result.Failure<Order>(slot.Error);
                }

                var hold = await HoldAsync(order, now, cancellationToken);
                if (hold.IsFailure)
                {
                    return Result.Failure<Order>(hold.Error);
                }

                return await TakeDayAsync(order, profile, slot.Value, now, () => order.Pay(now), cancellationToken);
            },
            order => notifier.StageAsync(
                order.BloggerUserId,
                NotificationCategory.Orders,
                $"Заказ оплачен: {order.CompanyName}",
                $"Деньги заказчика заморожены на платформе. {Capital(Day(order.PublishOn))} опубликуйте пост и пришлите ссылку на него в заказе.",
                $"orders/{order.Id}",
                $"""
                Здравствуйте!

                {order.CompanyName} оплатил(а) заказ на {Day(order.PublishOn)}: {FormatText(order)}.
                Деньги заморожены на платформе и придут на ваш баланс после выхода поста: {notifier.Link($"orders/{order.Id}")}
                """,
                order.Id,
                cancellationToken),
            cancellationToken);

        return await AfterAsync(result, companyUserId, cancellationToken);
    }

    /// <summary>
    /// Свободные места в дне для площадки и формата: день отмечен свободным, а оплаченных заказов меньше, чем «реклам в день»
    /// у цены (ADR 0023) или особое число на этот день. Возвращает, сколько мест свободно до этого заказа.
    /// Заказ со своей ценой (<paramref name="ownTerms"/>, из задания или предложения) возможен и для формата, которого нет в прайсе: тогда место в дне одно.
    /// </summary>
    private async Task<Result<int>> SlotAsync(BloggerProfile profile, Guid channelId, AdFormat format, DateOnly day, bool ownTerms, CancellationToken cancellationToken)
    {
        if (!profile.IsFreeOn(channelId, day))
        {
            return Result.Failure<int>(OrderErrors.DayNotFree);
        }

        var limit = OrderSlots.DayLimit(profile, channelId, format, day, ownTerms);
        var taken = await db.Orders.TakingSlot()
            .CountAsync(o => o.ChannelId == channelId && o.Format == format && o.PublishOn == day, cancellationToken);
        return taken >= limit ? Result.Failure<int>(OrderErrors.DayNotFree) : Result.Success(limit - taken);
    }

    private Task<BloggerProfile> LoadBloggerAsync(Guid profileId, CancellationToken cancellationToken) =>
        db.BloggerProfiles
            .Include(p => p.Availability)
            .Include(p => p.DayLimits)
            .Include(p => p.Channels).ThenInclude(c => c.Prices)
            .AsSplitQuery()
            .FirstAsync(p => p.Id == profileId, cancellationToken);

    /// <summary>Кто заказывает: компания по своему профилю или блогер — тогда он виден как @основной аккаунт (ADR 0023).</summary>
    private async Task<Customer?> CustomerAsync(Guid userId, CancellationToken cancellationToken)
    {
        var company = await db.CompanyProfiles.FirstOrDefaultAsync(c => c.UserId == userId, cancellationToken);
        if (company is not null)
        {
            return new Customer(company.Id, company.Name, company.Phone, IsBlogger: false);
        }

        var blogger = await db.BloggerProfiles.Include(p => p.Channels)
            .FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        if (blogger is null)
        {
            return null;
        }

        var name = blogger.MainChannel is { } main ? $"@{main.Handle}" : blogger.DisplayName;
        return new Customer(blogger.Id, name, blogger.Phone, IsBlogger: true);
    }

    private sealed record Customer(Guid ProfileId, string Name, string? Phone, bool IsBlogger);

    /// <summary>Кошелёк компании → эскроу заказа на часть через сайт. «Не хватает денег» — Result, ничего не списано.</summary>
    private Task<Result> HoldAsync(Order order, DateTimeOffset now, CancellationToken cancellationToken) =>
        HoldAsync(order, order.OnlineMinor, referenceId: null, now, cancellationToken);

    /// <param name="referenceId">Доп, за который доплачивают; null — сам заказ.</param>
    private async Task<Result> HoldAsync(Order order, long amount, Guid? referenceId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var wallet = await book.WalletAsync(order.CompanyUserId, order.Currency, cancellationToken);
        var escrow = await book.EscrowAsync(order.Id, order.Currency, cancellationToken);
        var hold = Ledger.Post(
            TransactionType.OrderHold,
            now,
            order.Id,
            referenceId,
            new Leg(wallet, -amount),
            new Leg(escrow, amount));
        if (hold.IsFailure)
        {
            return Result.Failure(hold.Error);
        }

        book.Record(hold.Value);
        return Result.Success();
    }

    /// <summary>
    /// Деньги в эскроу — заказ переходит в «принят» и занимает место в дне (ADR 0023). Если это было последнее место
    /// для площадки и формата, остальные неоплаченные заявки на этот день закрываются, их заказчикам уходит уведомление.
    /// </summary>
    private async Task<Result<Order>> TakeDayAsync(
        Order order, BloggerProfile profile, int freeBefore, DateTimeOffset now, Func<Result> transition, CancellationToken cancellationToken)
    {
        var moved = transition();
        if (moved.IsFailure)
        {
            return Result.Failure<Order>(moved.Error);
        }

        profile.NoteBooking(now);
        if (freeBefore > 1)
        {
            return Result.Success(order);
        }

        var rivals = await db.Orders
            .Where(o => o.Id != order.Id && o.ChannelId == order.ChannelId && o.Format == order.Format && o.PublishOn == order.PublishOn
                && o.PaymentDue && (o.Status == OrderStatus.AwaitingBlogger || o.Status == OrderStatus.AwaitingPayment))
            .ToListAsync(cancellationToken);
        foreach (var rival in rivals)
        {
            if (rival.CloseDayTaken(now).IsFailure)
            {
                continue;
            }

            await notifier.StageAsync(
                rival.CompanyUserId,
                NotificationCategory.Orders,
                $"@{rival.Handle}: день {Day(rival.PublishOn)} занят",
                "Этот день у блогера занял другой заказ. Деньги с вас не списывались — выберите другой день.",
                $"orders/{rival.Id}",
                $"""
                Здравствуйте!

                Заявка к @{rival.Handle} на {Day(rival.PublishOn)} закрыта: этот день занял другой заказ.
                Деньги с вас не списывались. Выберите другой свободный день: {notifier.Link($"bloggers/{rival.BloggerProfileId}")}
                """,
                rival.Id,
                cancellationToken);
            rivalsClosed.Add(rival);
        }

        return Result.Success(order);
    }

    private Task StageAcceptedAsync(Order order, CancellationToken cancellationToken) => notifier.StageAsync(
        order.CompanyUserId,
        NotificationCategory.Orders,
        $"@{order.Handle} принял заказ",
        $"@{order.Handle} выйдет с рекламой {Day(order.PublishOn)}. {MoneyText.Format(order.OnlineMinor, order.Currency)} заморожены до выхода поста.",
        $"orders/{order.Id}",
        $"""
        Здравствуйте!

        @{order.Handle} принял заказ на {Day(order.PublishOn)}: {FormatText(order)}.
        {MoneyText.Format(order.OnlineMinor, order.Currency)} списаны с баланса и заморожены до выхода поста.
        Когда пост выйдет, блогер пришлёт ссылку, а мы попросим вас подтвердить: {notifier.Link($"orders/{order.Id}")}
        """,
        order.Id,
        cancellationToken);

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
            $"@{order.Handle} отказался от заявки",
            $"Причина: {Sentence(order.CloseReason)} {MoneyBackText(order)}",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            @{order.Handle} не возьмёт заказ на {Day(order.PublishOn)}. Причина: {order.CloseReason}

            {MoneyBackText(order)} Можно выбрать другого блогера: {notifier.Link("catalog")}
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
            $"Заказ отменён: {order.CompanyName}",
            $"Заказчик отменил заказ на {Day(order.PublishOn)}{(order.CloseReason is null ? "." : $". Причина: {Sentence(order.CloseReason)}")} День снова свободен.",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            {order.CompanyName} отменил(а) заказ на {Day(order.PublishOn)}.{(order.CloseReason is null ? string.Empty : $" Причина: {order.CloseReason}")}
            Подробности: {notifier.Link($"orders/{order.Id}")}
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
            $"Откройте пост по ссылке в заказе и подтвердите до {Local(order.AutoCompleteAt!.Value, order)}. Если не ответить, оплата уйдёт блогеру автоматически.",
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
        return order is null ? Result.Failure<OrderResponse>(OrderErrors.NotFound) : Result.Success((await ForStaffAsync([order], cancellationToken))[0]);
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
            $"Спор по посту: {order.CompanyName}",
            $"Заказчик не подтвердил пост и открыл спор. Деньги ждут решения модератора — объясните в переписке заказа, что всё сделано по задаче.",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            {order.CompanyName} не подтвердил(а) пост по заказу на {Day(order.PublishOn)}. Что не так, по словам заказчика:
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
        return await ForStaffAsync(list, cancellationToken);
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
                    $"Спор решён: заказ на {Day(disputed.PublishOn)}",
                    $"{outcome} Комментарий модератора: {disputed.Resolution}",
                    $"orders/{disputed.Id}",
                    $"""
                    Здравствуйте!

                    Модератор рассмотрел спор по заказу на {Day(disputed.PublishOn)}. {outcome}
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
        return Result.Success((await ForStaffAsync([order], cancellationToken))[0]);
    }

    public async Task<int> SweepAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var due = await db.Orders.AsNoTracking()
            .Where(o => (o.Status == OrderStatus.AwaitingBlogger && o.RespondBy <= now)
                || (o.Status == OrderStatus.AwaitingPayment && o.PayBy <= now)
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

                var wasUnpaid = order.Status == OrderStatus.AwaitingPayment;
                var expired = order.Expire(moment);
                if (expired.IsFailure)
                {
                    return Result.Failure<Order>(expired.Error);
                }

                await RefundAsync(order, moment, cancellationToken);
                await (wasUnpaid ? StagePaymentExpiredAsync(order, cancellationToken) : StageExpiredAsync(order, cancellationToken));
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

    /// <summary>Эскроу → обратно в кошелёк компании. Заявка без оплаты (ADR 0022) — возвращать нечего.</summary>
    private async Task RefundAsync(Order order, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (order.PaymentDue)
        {
            return;
        }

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
        $"{MoneyText.Format(order.BloggerPayoutMinor, order.Currency)} за заказ {order.CompanyName} на {Day(order.PublishOn)} — на вашем балансе, сбор платформы уже вычтен.",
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
            $"{MoneyBackText(order)} Можно выбрать другого блогера.",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            @{order.Handle} не ответил на заказ на {Day(order.PublishOn)} вовремя.
            {MoneyBackText(order)} Выбрать другого блогера: {notifier.Link("catalog")}
            """,
            order.Id,
            cancellationToken);
        await notifier.StageAsync(
            order.BloggerUserId,
            NotificationCategory.Orders,
            "Заказ отменён: не было ответа",
            $"Вы не ответили на заказ {order.CompanyName} на {Day(order.PublishOn)}. Держите календарь свободных дат актуальным.",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            Вы не ответили на заказ {order.CompanyName} на {Day(order.PublishOn)}, и он отменился.
            Чтобы не пропускать заказы, держите календарь свободных дат актуальным: {notifier.Link("blogger")}
            """,
            order.Id,
            cancellationToken);
    }

    /// <summary>Изменение и уведомление сторонам — одним SaveChanges; конфликт версий повторяет всё по свежим данным.</summary>
    private Task<Result<Order>> TransitionAsync(Func<Task<Result<Order>>> change, Func<Order, Task> stage, CancellationToken cancellationToken) =>
        ConflictRetry.RunAsync(db, async () =>
        {
            rivalsClosed.Clear();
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
        foreach (var rival in rivalsClosed)
        {
            await realtime.OrderChangedAsync(rival.Id, rival.CompanyUserId, rival.BloggerUserId, cancellationToken);
        }

        rivalsClosed.Clear();
        return Result.Success(await RespondAsync(order, viewerId, cancellationToken));
    }

    /// <summary>Что зависит от того, кто смотрит: непрочитанные сообщения и можно ли оставить отзыв.</summary>
    /// <param name="CompanyLogoUrl">Логотип заказчика — блогер видит, от кого заказ; у сотрудников не показываем.</param>
    /// <param name="Side">Кем смотрящий приходится заказу: заказчик (компания или блогер-заказчик), исполнитель или сотрудник.</param>
    internal sealed record OrderView(int UnreadMessages, bool CanReview, bool ReviewedByMe, string? CompanyLogoUrl = null, OrderSideCode Side = OrderSideCode.Staff, IReadOnlyList<OrderAddon>? Addons = null)
    {
        public static readonly OrderView Staff = new(0, false, false);
    }

    private async Task<OrderResponse> RespondAsync(Order order, Guid viewerId, CancellationToken cancellationToken) =>
        ToResponse(order, (await ViewsAsync(viewerId, [order], cancellationToken))[order.Id]);

    private async Task<Dictionary<Guid, OrderView>> ViewsAsync(Guid viewerId, IReadOnlyCollection<Order> list, CancellationToken cancellationToken)
    {
        var ids = list.Select(o => o.Id).ToList();
        // Непрочитанные считает база: чужие сообщения позже отметки «прочитано» (или все, если отметки нет).
        // Раньше сюда приходили все сообщения всех заказов и считались в памяти — чем длиннее переписки, тем дольше.
        var unreadByOrder = await db.OrderMessages.AsNoTracking()
            .Where(m => ids.Contains(m.OrderId) && m.AuthorUserId != viewerId
                && !db.OrderReadMarks.Any(r => r.OrderId == m.OrderId && r.UserId == viewerId && r.ReadAt >= m.CreatedAt))
            .GroupBy(m => m.OrderId)
            .Select(g => new { OrderId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.OrderId, x => x.Count, cancellationToken);
        var reviewed = (await db.Reviews.AsNoTracking()
            .Where(r => ids.Contains(r.OrderId) && r.AuthorUserId == viewerId)
            .Select(r => r.OrderId)
            .ToListAsync(cancellationToken)).ToHashSet();
        var companyIds = list.Select(o => o.CompanyProfileId).Distinct().ToList();
        var logos = await db.CompanyProfiles.AsNoTracking()
            .Where(p => companyIds.Contains(p.Id) && p.LogoFileId != null)
            .ToDictionaryAsync(p => p.Id, p => p.LogoFileId, cancellationToken);

        var addons = await AddonsAsync(ids, cancellationToken);
        var now = time.GetUtcNow();
        return list.ToDictionary(o => o.Id, o =>
        {
            var unread = unreadByOrder.GetValueOrDefault(o.Id);
            var mine = reviewed.Contains(o.Id);
            var canReview = !mine
                && o.Status == OrderStatus.Completed
                && o.ClosedAt is { } closed && now <= closed.AddDays(Review.WindowDays);
            var logo = logos.TryGetValue(o.CompanyProfileId, out var logoId) ? ProfileMapping.MediaUrl(logoId) : null;
            var side = o.CompanyUserId == viewerId ? OrderSideCode.Company : OrderSideCode.Blogger;
            return new OrderView(unread, canReview, mine, logo, side, [.. addons[o.Id]]);
        });
    }

    /// <summary>«Сегодня» по Ташкенту: время у всех одно, свой часовой пояс никто не настраивает (ADR 0020).</summary>
    private DateOnly PlatformToday(DateTimeOffset now) => ProfileValidation.Today(Market.DefaultTimeZone, now);

    /// <summary>Начало дня по времени платформы, в UTC: PostgreSQL хранит timestamptz только с нулевым смещением.</summary>
    internal static DateTimeOffset StartOfDay(DateOnly day, string timeZoneId)
    {
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var found) ? found : TimeZoneInfo.Utc;
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a <= b ? a : b;

    /// <summary>
    /// До когда блогер отвечает на заявку и заказчик оплачивает: до начала дня выхода, а заявка на сегодня —
    /// до конца сегодняшнего дня (по Ташкенту).
    /// </summary>
    private DateTimeOffset DecideBy(DateOnly publishOn, DateTimeOffset now)
    {
        var today = PlatformToday(now);
        return StartOfDay(publishOn > today ? publishOn : today.AddDays(1), Market.DefaultTimeZone);
    }

    private string Local(DateTimeOffset moment, Order order)
    {
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(Market.DefaultTimeZone, out var found) ? found : TimeZoneInfo.Utc;
        // «15 декабря, 18:00»: так пишут люди; время — по Ташкенту, как везде на платформе.
        return TimeZoneInfo.ConvertTime(moment, zone).ToString("d MMMM, HH:mm", Russian)
            + (order.Currency == "UZS" ? string.Empty : " UTC");
    }

    private static readonly System.Globalization.CultureInfo Russian = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");

    /// <summary>«15 декабря» — день выхода словами, а не «15.12.2026».</summary>
    internal static string Day(DateOnly day) => day.ToString("d MMMM", Russian);

    /// <summary>Компания не оплатила принятую заявку вовремя: обеим сторонам.</summary>
    private async Task StagePaymentExpiredAsync(Order order, CancellationToken cancellationToken)
    {
        await notifier.StageAsync(
            order.CompanyUserId,
            NotificationCategory.Orders,
            $"Заявка к @{order.Handle} закрыта: не было оплаты",
            "Время на оплату вышло. Деньги не списывались — можно отправить новую заявку.",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            @{order.Handle} принял заявку на {Day(order.PublishOn)}, но оплаты не было вовремя, и заявка закрылась.
            Деньги не списывались. Отправить новую заявку: {notifier.Link($"bloggers/{order.BloggerProfileId}")}
            """,
            order.Id,
            cancellationToken);
        await notifier.StageAsync(
            order.BloggerUserId,
            NotificationCategory.Orders,
            "Заявка закрыта: заказчик не оплатил",
            $"{order.CompanyName} не оплатил(а) заявку на {Day(order.PublishOn)} вовремя. День остаётся свободным.",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            {order.CompanyName} не оплатил(а) принятую заявку на {Day(order.PublishOn)} вовремя, и она закрылась.
            День остаётся свободным в вашем календаре: {notifier.Link("blogger")}
            """,
            order.Id,
            cancellationToken);
    }

    /// <summary>«300 000 сум вернулись на баланс.» — если деньги были заморожены, иначе «Деньги не списывались.»</summary>
    private static string MoneyBackText(Order order) => order.PaymentDue
        ? "Деньги не списывались."
        : $"{MoneyText.Format(order.OnlineMinor, order.Currency)} вернулись на баланс.";

    /// <summary>« (из них 4 000 000 сум наличными, вне платформы)» или пусто.</summary>
    private static string CashNote(Order order) => order.CashMinor > 0
        ? $" (из них {MoneyText.Format(order.CashMinor, order.Currency)} наличными, вне платформы)"
        : string.Empty;

    /// <summary>Причина от человека — законченным предложением, чтобы следующая фраза не слиплась с ней.</summary>
    private static string Sentence(string? reason)
    {
        var text = string.IsNullOrWhiteSpace(reason) ? "не указана" : reason.Trim();
        return text[^1] is '.' or '!' or '?' ? text : text + ".";
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0], Russian) + text[1..];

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
            MoneyDto.From(Money.Create(order.PlatformFeeMinor + order.CommissionMinor, currency)),
            order.Topic,
            order.CompanyPhone,
            order.PayBy?.UtcDateTime,
            order.PaymentDue,
            order.CustomerIsBlogger,
            view.Side,
            order.TaskId,
            order.ChannelId,
            order.PitchId,
            ToResponse(order, view.Addons ?? [], currency));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Сроки заказа {OrderId}: пропущен ({Code}).")]
    private static partial void LogSkipped(ILogger logger, Guid orderId, string code);
}
