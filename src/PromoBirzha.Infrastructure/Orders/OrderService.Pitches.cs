using Microsoft.EntityFrameworkCore;
using PromoBirzha.Application.Orders;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Domain.Offers;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Infrastructure.Payments;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Orders;

/// <summary>Заказ из предложения блогера (ADR 0040).</summary>
internal sealed partial class OrderService
{
    /// <summary>
    /// Сторона согласилась на последние условия: другая назвала их сама, значит согласны обе. Заказ сразу принят, деньги
    /// замораживаются; не хватает — ждёт оплаты компании (ADR 0022). Предложение и заказ меняются одной транзакцией.
    /// </summary>
    public async Task<Result<OrderResponse>> AcceptPitchAsync(Guid userId, Guid pitchId, int round, CancellationToken cancellationToken)
    {
        // Повторное нажатие или обрыв связи: уже договорились — отдаём тот же заказ.
        var done = await db.Pitches.AsNoTracking()
            .Where(p => p.Id == pitchId && p.OrderId != null && (p.CompanyUserId == userId || p.BloggerUserId == userId))
            .Select(p => p.OrderId)
            .FirstOrDefaultAsync(cancellationToken);
        if (done is { } existing)
        {
            return await GetAsync(userId, existing, cancellationToken);
        }

        var result = await TransitionAsync(
            () => PlacePitchAsync(userId, pitchId, round, cancellationToken),
            order => StagePitchAcceptedAsync(order, byCompany: order.CompanyUserId == userId, cancellationToken),
            cancellationToken);
        return await AfterAsync(result, userId, cancellationToken);
    }

    private async Task<Result<Order>> PlacePitchAsync(Guid userId, Guid pitchId, int round, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var pitch = await db.Pitches.FirstOrDefaultAsync(p => p.Id == pitchId, cancellationToken);
        if (pitch?.SideOf(userId) is not { } side)
        {
            return Result.Failure<Order>(PitchErrors.NotFound);
        }

        var can = pitch.CanAnswer(side, round, now);
        if (can.IsFailure)
        {
            return Result.Failure<Order>(can.Error);
        }

        if (pitch.PublishOn is not { } day)
        {
            return Result.Failure<Order>(PitchErrors.DayRequired);
        }

        var customer = await CustomerAsync(pitch.CompanyUserId, cancellationToken);
        if (customer is null || string.IsNullOrEmpty(customer.Phone))
        {
            return Result.Failure<Order>(side == OrderSide.Company ? OrderErrors.CompanyPhoneRequired : PitchErrors.CompanyNotReady);
        }

        var profile = await LoadBloggerAsync(pitch.BloggerProfileId, cancellationToken);
        var channel = profile.FindChannel(pitch.ChannelId);
        if (channel is null || !channel.IsOwnershipVerified || !Market.AdsAllowed(channel.Platform))
        {
            return Result.Failure<Order>(PitchErrors.ChannelGone);
        }

        var slot = await SlotAsync(profile, channel.Id, pitch.Format, day, ownTerms: true, cancellationToken);
        if (slot.IsFailure)
        {
            return Result.Failure<Order>(slot.Error);
        }

        var order = Order.Place(
            new OrderDraft(
                pitch.Id,
                pitch.CompanyUserId,
                customer.ProfileId,
                customer.Name,
                profile.UserId,
                profile.Id,
                profile.DisplayName,
                channel.Id,
                channel.Platform,
                channel.Handle,
                pitch.Format,
                pitch.Price,
                CashMinor: 0,
                PinHours: null,
                pitch.KeepDays,
                payments.Value.PlatformFeeMinor(Market.GetCurrency()),
                day,
                pitch.Text,
                pitch.Title,
                customer.Phone,
                customer.IsBlogger,
                PitchId: pitch.Id),
            now,
            DecideBy(day, now));
        db.Orders.Add(order);

        var placed = await AcceptChosenAsync(order, profile, slot.Value, now, cancellationToken);
        if (placed.IsFailure)
        {
            return placed;
        }

        var accepted = pitch.Accept(side, round, order.Id, now);
        return accepted.IsFailure ? Result.Failure<Order>(accepted.Error) : Result.Success(order);
    }

    private Task StagePitchAcceptedAsync(Order order, bool byCompany, CancellationToken cancellationToken)
    {
        var unpaid = order.Status == OrderStatus.AwaitingPayment;
        var price = MoneyText.Format(order.PriceMinor, order.Currency);
        var payBy = unpaid ? Local(order.PayBy!.Value, order) : null;
        var who = byCompany ? order.CompanyName : $"@{order.Handle}";
        var next = (byCompany, unpaid) switch
        {
            (true, false) => $"Деньги заморожены на платформе. {Capital(Day(order.PublishOn))} опубликуйте рекламу и пришлите ссылку.",
            (true, true) => $"Ждём оплату компании до {payBy}. Пока не публикуйте рекламу, мы напишем, когда деньги придут.",
            (false, false) => $"{price} заморожены на вашем балансе до выхода рекламы. День выхода — {Day(order.PublishOn)}.",
            (false, true) => $"На балансе не хватает денег. Пополните его и оплатите заказ до {payBy}, иначе он закроется.",
        };
        return notifier.StageAsync(
            byCompany ? order.BloggerUserId : order.CompanyUserId,
            NotificationCategory.Orders,
            $"Договорились: {who}",
            $"«{order.Topic}», {price}. {next}",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            {who} принимает условия по «{order.Topic}»: {FormatText(order)} на {Day(order.PublishOn)} за {price}.
            {next}
            Заказ: {notifier.Link($"orders/{order.Id}")}
            """,
            order.Id,
            cancellationToken);
    }
}
