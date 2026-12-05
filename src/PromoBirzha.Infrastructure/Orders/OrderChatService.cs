using Microsoft.EntityFrameworkCore;
using Npgsql;
using PromoBirzha.Application.Abstractions;
using PromoBirzha.Application.Audit;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Orders;
using PromoBirzha.Domain.Audit;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Infrastructure.Notifications;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Orders;

/// <summary>
/// Переписка в заказе. Стороны пишут, пока заказ открыт и ещё 30 дней после закрытия;
/// модератор читает всегда, а пишет только в открытом споре.
/// Уведомление о сообщении уходит, только если у получателя не было непрочитанных в этом заказе:
/// один разговор — одно уведомление, пока человек не откроет переписку.
/// </summary>
internal sealed class OrderChatService(
    AppDbContext db,
    IOrderRealtime realtime,
    Notifier notifier,
    IAuditLog audit,
    TimeProvider time) : IOrderChatService
{
    public const int PageSize = 50;
    public const int ClosedChatDays = 30;

    public async Task<Result<MessagesPageResponse>> MessagesAsync(Guid userId, bool isStaff, Guid orderId, Guid? before, CancellationToken cancellationToken)
    {
        var order = await FindAsync(userId, isStaff, orderId, cancellationToken);
        if (order is null)
        {
            return Result.Failure<MessagesPageResponse>(OrderErrors.NotFound);
        }

        var query = db.OrderMessages.AsNoTracking().Where(m => m.OrderId == orderId);
        if (before is { } beforeId)
        {
            var anchor = await db.OrderMessages.AsNoTracking()
                .Where(m => m.Id == beforeId && m.OrderId == orderId)
                .Select(m => new { m.CreatedAt })
                .FirstOrDefaultAsync(cancellationToken);
            if (anchor is null)
            {
                return Result.Failure<MessagesPageResponse>(FieldErrors.Single("before", "Сообщение не найдено."));
            }

            query = query.Where(m => m.CreatedAt < anchor.CreatedAt);
        }

        // Берём на одно больше, чтобы узнать, есть ли ещё более старые.
        var page = await query
            .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id)
            .Take(PageSize + 1)
            .ToListAsync(cancellationToken);

        var items = page.Take(PageSize).Reverse().Select(ToResponse).ToList();
        return Result.Success(new MessagesPageResponse(items, page.Count > PageSize));
    }

    public async Task<Result<MessageResponse>> SendAsync(Guid userId, bool isStaff, Guid orderId, SendMessageRequest request, CancellationToken cancellationToken)
    {
        var text = request.Text?.Trim() ?? string.Empty;
        if (text.Length is 0 or > OrderMessage.MaxLength)
        {
            return Result.Failure<MessageResponse>(FieldErrors.Single("text", $"Сообщение — от 1 до {OrderMessage.MaxLength} символов."));
        }

        if (request.ClientId == Guid.Empty)
        {
            return Result.Failure<MessageResponse>(FieldErrors.Single("clientId", "Нужен случайный UUID сообщения."));
        }

        var order = await FindAsync(userId, isStaff, orderId, cancellationToken);
        if (order is null)
        {
            return Result.Failure<MessageResponse>(OrderErrors.NotFound);
        }

        var existing = await db.OrderMessages.AsNoTracking()
            .FirstOrDefaultAsync(m => m.AuthorUserId == userId && m.ClientId == request.ClientId, cancellationToken);
        if (existing is not null)
        {
            return Result.Success(ToResponse(existing));
        }

        var now = time.GetUtcNow();
        var side = SideOf(order, userId);
        if (side == OrderSide.Staff && order.Status != OrderStatus.Disputed)
        {
            return Result.Failure<MessageResponse>(Error.Forbidden("order.chat_staff_only_in_dispute", "Модератор пишет в переписку только во время спора."));
        }

        if (side != OrderSide.Staff && order.ClosedAt is { } closed && now > closed.AddDays(ClosedChatDays))
        {
            return Result.Failure<MessageResponse>(OrderErrors.ChatClosed);
        }

        var message = OrderMessage.Write(orderId, userId, side, text, request.ClientId, now);
        db.OrderMessages.Add(message);
        await MoveReadMarkAsync(orderId, userId, now, cancellationToken);
        await StageNotificationsAsync(order, userId, side, text, cancellationToken);
        if (side == OrderSide.Staff)
        {
            audit.Record(AuditActions.StaffMessage, "order", orderId, Preview(text));
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Тот же clientId пришёл дважды одновременно — отдаём сохранённое.
            db.ChangeTracker.Clear();
            var saved = await db.OrderMessages.AsNoTracking()
                .FirstAsync(m => m.AuthorUserId == userId && m.ClientId == request.ClientId, cancellationToken);
            return Result.Success(ToResponse(saved));
        }

        var response = ToResponse(message);
        await realtime.MessageAddedAsync(response, order.CompanyUserId, order.BloggerUserId, cancellationToken);
        return Result.Success(response);
    }

    public async Task<Result> MarkReadAsync(Guid userId, Guid orderId, CancellationToken cancellationToken)
    {
        var order = await FindAsync(userId, isStaff: false, orderId, cancellationToken);
        if (order is null)
        {
            return Result.Failure(OrderErrors.NotFound);
        }

        await MoveReadMarkAsync(orderId, userId, time.GetUtcNow(), cancellationToken);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Две вкладки отметили прочитанным одновременно — вторая отметка не нужна.
        }

        return Result.Success();
    }

    public async Task<bool> CanWatchAsync(Guid userId, bool isStaff, Guid orderId, CancellationToken cancellationToken) =>
        await FindAsync(userId, isStaff, orderId, cancellationToken) is not null;

    private Task<Order?> FindAsync(Guid userId, bool isStaff, Guid orderId, CancellationToken cancellationToken) =>
        db.Orders.AsNoTracking().FirstOrDefaultAsync(
            o => o.Id == orderId && (isStaff || o.CompanyUserId == userId || o.BloggerUserId == userId),
            cancellationToken);

    private async Task MoveReadMarkAsync(Guid orderId, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var mark = await db.OrderReadMarks.FirstOrDefaultAsync(m => m.OrderId == orderId && m.UserId == userId, cancellationToken);
        if (mark is null)
        {
            db.OrderReadMarks.Add(new OrderReadMark(orderId, userId, now));
        }
        else
        {
            mark.MoveTo(now);
        }
    }

    private async Task StageNotificationsAsync(Order order, Guid authorId, OrderSide side, string text, CancellationToken cancellationToken)
    {
        var from = side switch
        {
            OrderSide.Company => order.CompanyName,
            OrderSide.Blogger => order.BloggerName,
            _ => "Модератор",
        };
        var preview = Preview(text);
        foreach (var recipient in new[] { order.CompanyUserId, order.BloggerUserId })
        {
            if (recipient == authorId || await HasUnreadAsync(order.Id, recipient, cancellationToken))
            {
                continue;
            }

            await notifier.StageAsync(
                recipient,
                NotificationCategory.Messages,
                $"Новое сообщение: {from}",
                preview,
                $"orders/{order.Id}",
                $"""
                Здравствуйте!

                {from} — в переписке заказа на {order.PublishOn:dd.MM.yyyy}:

                {preview}

                Ответить: {notifier.Link($"orders/{order.Id}")}
                """,
                order.Id,
                cancellationToken);
        }
    }

    /// <summary>Есть ли у получателя непрочитанные сообщения в заказе (до нового).</summary>
    private async Task<bool> HasUnreadAsync(Guid orderId, Guid userId, CancellationToken cancellationToken)
    {
        var readAt = await db.OrderReadMarks.AsNoTracking()
            .Where(m => m.OrderId == orderId && m.UserId == userId)
            .Select(m => (DateTimeOffset?)m.ReadAt)
            .FirstOrDefaultAsync(cancellationToken);
        return await db.OrderMessages.AnyAsync(
            m => m.OrderId == orderId && m.AuthorUserId != userId && (readAt == null || m.CreatedAt > readAt),
            cancellationToken);
    }

    private static string Preview(string text) => text.Length <= 300 ? text : text[..299] + "…";

    private static OrderSide SideOf(Order order, Guid userId) =>
        order.CompanyUserId == userId ? OrderSide.Company : order.BloggerUserId == userId ? OrderSide.Blogger : OrderSide.Staff;

    private static MessageResponse ToResponse(OrderMessage message) =>
        new(message.Id, message.OrderId, (OrderSideCode)(int)message.Side, message.Text, message.CreatedAt.UtcDateTime);
}
