using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Orders;

/// <summary>
/// Заказы: компания платит → деньги в эскроу → блогер соглашается и публикует → компания подтверждает →
/// деньги блогеру. Отказ, отмена или молчание блогера возвращают деньги компании.
/// </summary>
public interface IOrderService
{
    Task<Result<OrderResponse>> CreateAsync(Guid companyUserId, CreateOrderRequest request, CancellationToken cancellationToken);

    /// <summary>Компания выбрала отклик на своё задание: сразу принятый заказ по цене блогера (ADR 0036).</summary>
    Task<Result<OrderResponse>> ChooseReplyAsync(Guid companyUserId, Guid taskId, Guid replyId, CancellationToken cancellationToken);

    /// <summary>Сторона согласилась на последние условия предложения блогера: сразу принятый заказ (ADR 0040).</summary>
    Task<Result<OrderResponse>> AcceptPitchAsync(Guid userId, Guid pitchId, int round, CancellationToken cancellationToken);

    Task<IReadOnlyList<OrderResponse>> ListAsync(Guid userId, CancellationToken cancellationToken);

    Task<Result<OrderResponse>> GetAsync(Guid userId, Guid orderId, CancellationToken cancellationToken);

    /// <summary>Для модератора: любой заказ.</summary>
    Task<Result<OrderResponse>> GetForStaffAsync(Guid orderId, CancellationToken cancellationToken);

    Task<Result<OrderResponse>> AcceptAsync(Guid bloggerUserId, Guid orderId, CancellationToken cancellationToken);

    /// <summary>Компания оплачивает заявку, которую блогер принял, когда на балансе не хватало денег (ADR 0022).</summary>
    Task<Result<OrderResponse>> PayAsync(Guid companyUserId, Guid orderId, CancellationToken cancellationToken);

    Task<Result<OrderResponse>> DeclineAsync(Guid bloggerUserId, Guid orderId, DeclineOrderRequest request, CancellationToken cancellationToken);

    Task<Result<OrderResponse>> CancelAsync(Guid companyUserId, Guid orderId, CancelOrderRequest request, CancellationToken cancellationToken);

    Task<Result<OrderResponse>> PublishAsync(Guid bloggerUserId, Guid orderId, PublishOrderRequest request, CancellationToken cancellationToken);

    Task<Result<OrderResponse>> ConfirmAsync(Guid companyUserId, Guid orderId, CancellationToken cancellationToken);

    /// <summary>Компания оспаривает вышедший пост, пока не истекло время на проверку.</summary>
    Task<Result<OrderResponse>> OpenDisputeAsync(Guid companyUserId, Guid orderId, OpenDisputeRequest request, CancellationToken cancellationToken);

    /// <summary>Для модератора: заказы с открытым спором, старые сверху.</summary>
    Task<IReadOnlyList<OrderResponse>> DisputesAsync(CancellationToken cancellationToken);

    Task<Result<OrderResponse>> ResolveDisputeAsync(Guid staffId, Guid orderId, ResolveDisputeRequest request, CancellationToken cancellationToken);

    /// <summary>Предложить доп к заказу в работе (ADR 0044): любая сторона.</summary>
    Task<Result<OrderResponse>> OfferAddonAsync(Guid userId, Guid orderId, OfferAddonRequest request, CancellationToken cancellationToken);

    /// <summary>Согласиться на доп другой стороны: деньги заказчика сразу добавляются в эскроу.</summary>
    Task<Result<OrderResponse>> AcceptAddonAsync(Guid userId, Guid orderId, Guid addonId, CancellationToken cancellationToken);

    Task<Result<OrderResponse>> DeclineAddonAsync(Guid userId, Guid orderId, Guid addonId, CancellationToken cancellationToken);

    /// <summary>Забрать свой доп, пока на него не ответили.</summary>
    Task<Result<OrderResponse>> WithdrawAddonAsync(Guid userId, Guid orderId, Guid addonId, CancellationToken cancellationToken);

    /// <summary>Сроки: вернуть деньги за неотвеченные заказы и отдать блогеру за неподтверждённые. Возвращает число заказов.</summary>
    Task<int> SweepAsync(CancellationToken cancellationToken);
}
