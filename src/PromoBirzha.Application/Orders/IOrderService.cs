using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Orders;

/// <summary>
/// Заказы: компания платит → деньги в эскроу → блогер соглашается и публикует → компания подтверждает →
/// деньги блогеру. Отказ, отмена или молчание блогера возвращают деньги компании.
/// </summary>
public interface IOrderService
{
    Task<Result<OrderResponse>> CreateAsync(Guid companyUserId, CreateOrderRequest request, CancellationToken cancellationToken);

    Task<IReadOnlyList<OrderResponse>> ListAsync(Guid userId, CancellationToken cancellationToken);

    Task<Result<OrderResponse>> GetAsync(Guid userId, Guid orderId, CancellationToken cancellationToken);

    Task<Result<OrderResponse>> AcceptAsync(Guid bloggerUserId, Guid orderId, CancellationToken cancellationToken);

    Task<Result<OrderResponse>> DeclineAsync(Guid bloggerUserId, Guid orderId, DeclineOrderRequest request, CancellationToken cancellationToken);

    Task<Result<OrderResponse>> CancelAsync(Guid companyUserId, Guid orderId, CancelOrderRequest request, CancellationToken cancellationToken);

    Task<Result<OrderResponse>> PublishAsync(Guid bloggerUserId, Guid orderId, PublishOrderRequest request, CancellationToken cancellationToken);

    Task<Result<OrderResponse>> ConfirmAsync(Guid companyUserId, Guid orderId, CancellationToken cancellationToken);

    /// <summary>Сроки: вернуть деньги за неотвеченные заказы и отдать блогеру за неподтверждённые. Возвращает число заказов.</summary>
    Task<int> SweepAsync(CancellationToken cancellationToken);
}
