using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Orders;

/// <summary>
/// Переписка по заказу: компания и блогер; модератор — читает всегда и пишет, пока открыт спор.
/// Чужой заказ — 404, как и в остальном API заказов.
/// </summary>
public interface IOrderChatService
{
    Task<Result<MessagesPageResponse>> MessagesAsync(Guid userId, bool isStaff, Guid orderId, Guid? before, CancellationToken cancellationToken);

    Task<Result<MessageResponse>> SendAsync(Guid userId, bool isStaff, Guid orderId, SendMessageRequest request, CancellationToken cancellationToken);

    /// <summary>Отметить переписку прочитанной до текущего момента.</summary>
    Task<Result> MarkReadAsync(Guid userId, Guid orderId, CancellationToken cancellationToken);

    /// <summary>Может ли пользователь подписаться на обновления заказа в реальном времени.</summary>
    Task<bool> CanWatchAsync(Guid userId, bool isStaff, Guid orderId, CancellationToken cancellationToken);
}
