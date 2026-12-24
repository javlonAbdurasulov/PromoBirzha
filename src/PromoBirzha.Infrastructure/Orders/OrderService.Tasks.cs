using Microsoft.EntityFrameworkCore;
using PromoBirzha.Application.Orders;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Domain.Tasks;
using PromoBirzha.Infrastructure.Payments;
using PromoBirzha.Infrastructure.Tasks;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Orders;

/// <summary>Заказ из задания (ADR 0036).</summary>
internal sealed partial class OrderService
{
    /// <summary>
    /// Компания выбрала отклик. Блогер уже согласился на свою цену и день, поэтому заказ сразу принят: деньги замораживаются
    /// и день занимается. Не хватает денег — заказ ждёт оплаты, как обычная принятая заявка (ADR 0022).
    /// Заказ, отклик и задание меняются одной транзакцией.
    /// </summary>
    public async Task<Result<OrderResponse>> ChooseReplyAsync(Guid companyUserId, Guid taskId, Guid replyId, CancellationToken cancellationToken)
    {
        // Повторное нажатие или обрыв связи: блогер уже выбран — отдаём тот же заказ.
        var chosen = await (
                from r in db.TaskReplies.AsNoTracking()
                where r.Id == replyId && r.TaskId == taskId && r.OrderId != null
                join t in db.AdTasks.AsNoTracking() on r.TaskId equals t.Id
                where t.CompanyUserId == companyUserId
                select r.OrderId)
            .FirstOrDefaultAsync(cancellationToken);
        if (chosen is { } existing)
        {
            return await GetAsync(companyUserId, existing, cancellationToken);
        }

        var result = await TransitionAsync(
            () => PlaceChosenAsync(companyUserId, taskId, replyId, cancellationToken),
            order => StageChosenAsync(order, cancellationToken),
            cancellationToken);
        return await AfterAsync(result, companyUserId, cancellationToken);
    }

    private async Task<Result<Order>> PlaceChosenAsync(Guid companyUserId, Guid taskId, Guid replyId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var today = PlatformToday(now);
        var task = await db.AdTasks.FirstOrDefaultAsync(t => t.Id == taskId && t.CompanyUserId == companyUserId, cancellationToken);
        if (task is null)
        {
            return Result.Failure<Order>(AdTaskErrors.NotFound);
        }

        var reply = await db.TaskReplies.FirstOrDefaultAsync(r => r.Id == replyId && r.TaskId == taskId, cancellationToken);
        if (reply is null)
        {
            return Result.Failure<Order>(AdTaskErrors.ReplyNotFound);
        }

        if (!task.AcceptsReplies(today))
        {
            return Result.Failure<Order>(AdTaskErrors.NotOpen);
        }

        if (reply.Status != TaskReplyStatus.Sent)
        {
            return Result.Failure<Order>(AdTaskErrors.ReplyDecided);
        }

        if (reply.PublishOn < today)
        {
            return Result.Failure<Order>(AdTaskErrors.ReplyDayPassed);
        }

        var customer = await CustomerAsync(companyUserId, cancellationToken);
        if (customer is null)
        {
            return Result.Failure<Order>(OrderErrors.CompanyProfileRequired);
        }

        if (string.IsNullOrEmpty(customer.Phone))
        {
            return Result.Failure<Order>(OrderErrors.CompanyPhoneRequired);
        }

        var profile = await LoadBloggerAsync(reply.BloggerProfileId, cancellationToken);
        var channel = profile.FindChannel(reply.ChannelId);
        if (channel is null || !channel.IsOwnershipVerified || channel.Platform != task.Platform || !Market.AdsAllowed(channel.Platform))
        {
            return Result.Failure<Order>(AdTaskErrors.ChannelGone);
        }

        var fee = payments.Value.PlatformFeeMinor(Market.GetCurrency());
        if (reply.PriceMinor < fee)
        {
            return Result.Failure<Order>(OrderErrors.CashPartTooLarge);
        }

        var slot = await SlotAsync(profile, channel.Id, task.Format, reply.PublishOn, ownTerms: true, cancellationToken);
        if (slot.IsFailure)
        {
            return Result.Failure<Order>(slot.Error);
        }

        var order = Order.Place(
            new OrderDraft(
                reply.Id,
                companyUserId,
                customer.ProfileId,
                customer.Name,
                profile.UserId,
                profile.Id,
                profile.DisplayName,
                channel.Id,
                channel.Platform,
                channel.Handle,
                task.Format,
                Money.Create(reply.PriceMinor, Currency.FromCode(task.Currency).Value),
                CashMinor: 0,
                PinHours: null,
                task.KeepDays,
                fee,
                reply.PublishOn,
                task.Brief,
                task.Title,
                customer.Phone,
                customer.IsBlogger,
                task.Id),
            now,
            DecideBy(reply.PublishOn, now));
        db.Orders.Add(order);

        var placed = await AcceptChosenAsync(order, profile, slot.Value, now, cancellationToken);
        if (placed.IsFailure)
        {
            return placed;
        }

        var picked = reply.Choose(order.Id, now);
        if (picked.IsFailure)
        {
            return Result.Failure<Order>(picked.Error);
        }

        var active = await db.ActiveChosen().CountAsync(r => r.TaskId == task.Id, cancellationToken) + 1;
        var noted = task.NoteChosen(active, today, now);
        if (noted.IsFailure)
        {
            return Result.Failure<Order>(noted.Error);
        }

        if (task.Status == AdTaskStatus.Filled)
        {
            await TaskNotices.DeclineWaitingAsync(db, notifier, task, reply.Id, now, cancellationToken);
        }

        return Result.Success(order);
    }

    private async Task<Result<Order>> AcceptChosenAsync(Order order, Domain.Profiles.BloggerProfile profile, int free, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var hold = await HoldAsync(order, now, cancellationToken);
        if (hold.IsSuccess)
        {
            return await TakeDayAsync(order, profile, free, now, () => order.Accept(now), cancellationToken);
        }

        if (hold.Error != PaymentErrors.InsufficientFunds)
        {
            return Result.Failure<Order>(hold.Error);
        }

        var waiting = order.AcceptAwaitingPayment(now, Min(now.AddHours(orders.Value.PayHours), DecideBy(order.PublishOn, now)));
        return waiting.IsFailure ? Result.Failure<Order>(waiting.Error) : Result.Success(order);
    }

    private Task StageChosenAsync(Order order, CancellationToken cancellationToken)
    {
        var unpaid = order.Status == OrderStatus.AwaitingPayment;
        var price = MoneyText.Format(order.PriceMinor, order.Currency);
        return notifier.StageAsync(
            order.BloggerUserId,
            NotificationCategory.Orders,
            $"Вас выбрали: {order.CompanyName}",
            unpaid
                ? $"«{order.Topic}», {price}. Ждём оплату компании до {Local(order.PayBy!.Value, order)} — потом день закрепится за вами."
                : $"«{order.Topic}», {price}. Деньги заморожены на платформе. {Capital(Day(order.PublishOn))} опубликуйте рекламу и пришлите ссылку.",
            $"orders/{order.Id}",
            $"""
            Здравствуйте!

            {order.CompanyName} выбрал(а) вас в задании «{order.Topic}»: {FormatText(order)} на {Day(order.PublishOn)} за {price}.
            {(unpaid
                ? $"Компания ещё не оплатила заказ, срок — до {Local(order.PayBy!.Value, order)}. Пока не публикуйте рекламу, мы напишем, когда деньги придут."
                : "Деньги заморожены на платформе и придут на ваш баланс после выхода рекламы.")}
            Задача и телефон заказчика: {notifier.Link($"orders/{order.Id}")}
            """,
            order.Id,
            cancellationToken);
    }
}
