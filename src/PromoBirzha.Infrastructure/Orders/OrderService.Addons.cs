using Microsoft.EntityFrameworkCore;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Offers;
using PromoBirzha.Application.Orders;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Infrastructure.Payments;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.Infrastructure.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Orders;

/// <summary>
/// Допы внутри заказа (ADR 0044). Согласие двигает деньги: кошелёк заказчика → эскроу заказа, и той же транзакцией растёт
/// цена заказа. Версия заказа меняется, поэтому доп не проскочит одновременно со ссылкой на пост или отменой.
/// </summary>
internal sealed partial class OrderService
{
    public async Task<Result<OrderResponse>> OfferAddonAsync(Guid userId, Guid orderId, OfferAddonRequest request, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (request.RequestId == Guid.Empty)
        {
            errors.Add("requestId", "Нужен случайный UUID запроса.");
        }

        var text = ProfileValidation.Text(errors, "text", request.Text, OrderAddon.TextMaxLength, required: true, OrderAddon.TextMinLength);
        var price = request.Price?.ToMoney();
        var max = checked(payments.Value.MaxTopUpSums * (long)Math.Pow(10, Market.GetCurrency().MinorUnitDigits));
        if (price is not { IsSuccess: true } || price.Value.Currency != Market.GetCurrency() || price.Value.MinorUnits <= 0 || price.Value.MinorUnits > max)
        {
            errors.Add("price", $"Укажите сумму больше нуля, не больше {MoneyText.Format(max, Market.Currency)}.");
        }

        if (errors.HasErrors)
        {
            return Result.Failure<OrderResponse>(errors.ToError());
        }

        var amount = price!.Value.MinorUnits;
        var offered = false;
        var result = await TransitionAsync(
            async () =>
            {
                offered = false;
                var order = await PartyOrderAsync(userId, orderId, cancellationToken);
                if (order is null)
                {
                    return Result.Failure<Order>(OrderErrors.NotFound);
                }

                var side = SideOf(order, userId);
                var addons = await db.OrderAddons.AsNoTracking().Where(a => a.OrderId == orderId).ToListAsync(cancellationToken);
                if (addons.Any(a => a.Side == side && a.RequestId == request.RequestId))
                {
                    return Result.Success(order);
                }

                if (order.Status != OrderStatus.Accepted || order.Currency != Market.Currency)
                {
                    return Result.Failure<Order>(OrderAddonErrors.WrongOrderStatus);
                }

                if (addons.Count >= OrderAddon.MaxTotal)
                {
                    return Result.Failure<Order>(OrderAddonErrors.TooMany);
                }

                if (addons.Count(a => a.Status == OrderAddonStatus.Offered) >= OrderAddon.MaxOpen)
                {
                    return Result.Failure<Order>(OrderAddonErrors.TooManyOpen);
                }

                // Заказчик предлагает то, за что может заплатить: блогер согласится — и деньги заморозятся сразу.
                if (side == OrderSide.Company
                    && ((await book.FindWalletAsync(userId, order.Currency, cancellationToken))?.Balance ?? 0) < amount)
                {
                    return Result.Failure<Order>(PaymentErrors.InsufficientFunds);
                }

                db.OrderAddons.Add(OrderAddon.Offer(orderId, request.RequestId, side, text!, amount, time.GetUtcNow()));
                offered = true;
                return Result.Success(order);
            },
            order => offered ? StageAddonOfferedAsync(order, SideOf(order, userId), text!, amount, cancellationToken) : Task.CompletedTask,
            cancellationToken);
        return await AfterAsync(result, userId, cancellationToken);
    }

    public async Task<Result<OrderResponse>> AcceptAddonAsync(Guid userId, Guid orderId, Guid addonId, CancellationToken cancellationToken)
    {
        OrderAddon? accepted = null;
        var result = await TransitionAsync(
            async () =>
            {
                accepted = null;
                var found = await AddonAsync(userId, orderId, addonId, cancellationToken);
                if (found is not var (order, addon))
                {
                    return Result.Failure<Order>(OrderAddonErrors.NotFound);
                }

                var now = time.GetUtcNow();
                var side = SideOf(order, userId);
                // Повтор после обрыва связи: согласие уже записано, второй раз деньги не двигаем.
                if (addon.Status == OrderAddonStatus.Accepted && addon.Side != side)
                {
                    return Result.Success(order);
                }

                var moved = addon.Accept(side, now);
                if (moved.IsFailure)
                {
                    return Result.Failure<Order>(moved.Error);
                }

                var added = order.AddAddon(addon.AmountMinor, now);
                if (added.IsFailure)
                {
                    return Result.Failure<Order>(added.Error);
                }

                var hold = await HoldAsync(order, addon.AmountMinor, addon.Id, now, cancellationToken);
                if (hold.IsFailure)
                {
                    return Result.Failure<Order>(
                        hold.Error == PaymentErrors.InsufficientFunds && side == OrderSide.Blogger ? OrderAddonErrors.CustomerHasNoMoney : hold.Error);
                }

                accepted = addon;
                return Result.Success(order);
            },
            order => accepted is null ? Task.CompletedTask : StageAddonAcceptedAsync(order, accepted, cancellationToken),
            cancellationToken);
        return await AfterAsync(result, userId, cancellationToken);
    }

    public Task<Result<OrderResponse>> DeclineAddonAsync(Guid userId, Guid orderId, Guid addonId, CancellationToken cancellationToken) =>
        CloseAddonAsync(userId, orderId, addonId, (addon, side, now) => addon.Decline(side, now), notify: true, cancellationToken);

    public Task<Result<OrderResponse>> WithdrawAddonAsync(Guid userId, Guid orderId, Guid addonId, CancellationToken cancellationToken) =>
        CloseAddonAsync(userId, orderId, addonId, (addon, side, now) => addon.Withdraw(side, now), notify: false, cancellationToken);

    private async Task<Result<OrderResponse>> CloseAddonAsync(
        Guid userId, Guid orderId, Guid addonId, Func<OrderAddon, OrderSide, DateTimeOffset, Result> close, bool notify, CancellationToken cancellationToken)
    {
        OrderAddon? closed = null;
        var result = await TransitionAsync(
            async () =>
            {
                var found = await AddonAsync(userId, orderId, addonId, cancellationToken);
                if (found is not var (order, addon))
                {
                    return Result.Failure<Order>(OrderAddonErrors.NotFound);
                }

                if (order.Status != OrderStatus.Accepted)
                {
                    return Result.Failure<Order>(OrderAddonErrors.WrongOrderStatus);
                }

                var moved = close(addon, SideOf(order, userId), time.GetUtcNow());
                closed = addon;
                return moved.IsFailure ? Result.Failure<Order>(moved.Error) : Result.Success(order);
            },
            order => notify ? StageAddonDeclinedAsync(order, closed!, cancellationToken) : Task.CompletedTask,
            cancellationToken);
        return await AfterAsync(result, userId, cancellationToken);
    }

    private Task<Order?> PartyOrderAsync(Guid userId, Guid orderId, CancellationToken cancellationToken) =>
        db.Orders.FirstOrDefaultAsync(o => o.Id == orderId && (o.CompanyUserId == userId || o.BloggerUserId == userId), cancellationToken);

    private async Task<(Order Order, OrderAddon Addon)?> AddonAsync(Guid userId, Guid orderId, Guid addonId, CancellationToken cancellationToken)
    {
        var order = await PartyOrderAsync(userId, orderId, cancellationToken);
        var addon = order is null ? null : await db.OrderAddons.FirstOrDefaultAsync(a => a.Id == addonId && a.OrderId == orderId, cancellationToken);
        return addon is null ? null : (order!, addon);
    }

    private static OrderSide SideOf(Order order, Guid userId) => order.CompanyUserId == userId ? OrderSide.Company : OrderSide.Blogger;

    private static string PartyName(Order order, OrderSide side) => side == OrderSide.Company ? order.CompanyName : $"@{order.Handle}";

    private static Guid OtherParty(Order order, OrderSide side) => side == OrderSide.Company ? order.BloggerUserId : order.CompanyUserId;

    private Task StageAddonOfferedAsync(Order order, OrderSide side, string text, long amount, CancellationToken cancellationToken) => notifier.StageAsync(
        OtherParty(order, side),
        NotificationCategory.Orders,
        $"{PartyName(order, side)} предлагает доп к заказу",
        $"{Sentence(text)} {(side == OrderSide.Company ? "Вам" : "Доплата")}: {MoneyText.Format(amount, order.Currency)}. Согласитесь или откажитесь в заказе.",
        $"orders/{order.Id}",
        $"""
        Здравствуйте!

        {PartyName(order, side)} предлагает дополнить заказ на {Day(order.PublishOn)}: {text}.
        Сумма — {MoneyText.Format(amount, order.Currency)} сверх цены заказа. Без вашего согласия ничего не меняется.
        Ответить: {notifier.Link($"orders/{order.Id}")}
        """,
        order.Id,
        cancellationToken);

    private Task StageAddonAcceptedAsync(Order order, OrderAddon addon, CancellationToken cancellationToken) => notifier.StageAsync(
        addon.Side == OrderSide.Company ? order.CompanyUserId : order.BloggerUserId,
        NotificationCategory.Orders,
        "Доп к заказу принят",
        $"{Sentence(addon.Text)} {MoneyText.Format(addon.AmountMinor, order.Currency)} добавлены к заказу и заморожены до выхода поста.",
        $"orders/{order.Id}",
        $"""
        Здравствуйте!

        Ваш доп к заказу на {Day(order.PublishOn)} приняли: {addon.Text}.
        {MoneyText.Format(addon.AmountMinor, order.Currency)} списаны с баланса заказчика и заморожены вместе с остальной суммой заказа.
        Заказ: {notifier.Link($"orders/{order.Id}")}
        """,
        order.Id,
        cancellationToken);

    private Task StageAddonDeclinedAsync(Order order, OrderAddon addon, CancellationToken cancellationToken) => notifier.StageAsync(
        addon.Side == OrderSide.Company ? order.CompanyUserId : order.BloggerUserId,
        NotificationCategory.Orders,
        "От допа к заказу отказались",
        $"{Sentence(addon.Text)} Сам заказ не изменился.",
        $"orders/{order.Id}",
        $"""
        Здравствуйте!

        От допа к заказу на {Day(order.PublishOn)} отказались: {addon.Text}.
        Сам заказ и его цена не изменились: {notifier.Link($"orders/{order.Id}")}
        """,
        order.Id,
        cancellationToken);

    private async Task<ILookup<Guid, OrderAddon>> AddonsAsync(IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken) =>
        (await db.OrderAddons.AsNoTracking()
            .Where(a => orderIds.Contains(a.OrderId))
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .ToListAsync(cancellationToken))
        .ToLookup(a => a.OrderId);

    /// <summary>Заказ глазами сотрудника: без непрочитанных и отзывов, но с допами — по ним тоже решают спор.</summary>
    private async Task<List<OrderResponse>> ForStaffAsync(IReadOnlyCollection<Order> list, CancellationToken cancellationToken)
    {
        var addons = await AddonsAsync([.. list.Select(o => o.Id)], cancellationToken);
        return list.Select(o => ToResponse(o, OrderView.Staff with { Addons = [.. addons[o.Id]] })).ToList();
    }

    private static List<OrderAddonResponse> ToResponse(Order order, IEnumerable<OrderAddon> addons, Currency currency) =>
        [.. addons.Select(a => new OrderAddonResponse(
            a.Id,
            a.Side == OrderSide.Company ? OfferSide.Company : OfferSide.Blogger,
            a.Text,
            MoneyDto.From(Money.Create(a.AmountMinor, currency)),
            a.Status == OrderAddonStatus.Offered && order.Status != OrderStatus.Accepted ? OrderAddonState.Lapsed : (OrderAddonState)(int)a.Status,
            a.CreatedAt.UtcDateTime,
            a.AnsweredAt?.UtcDateTime))];
}
