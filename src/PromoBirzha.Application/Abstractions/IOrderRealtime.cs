using PromoBirzha.Application.Orders;

namespace PromoBirzha.Application.Abstractions;

/// <summary>
/// Обновления заказа в реальном времени (SignalR). Сервисы сообщают «что изменилось», доставка — забота веб-слоя.
/// Сообщение не дошло (вкладка закрыта) — не страшно: всё лежит в базе и придёт при следующей загрузке.
/// </summary>
public interface IOrderRealtime
{
    Task MessageAddedAsync(MessageResponse message, Guid companyUserId, Guid bloggerUserId, CancellationToken cancellationToken);

    Task OrderChangedAsync(Guid orderId, Guid companyUserId, Guid bloggerUserId, CancellationToken cancellationToken);
}

/// <summary>Без веб-слоя (фоновые задачи вне API, тесты сервисов) — обновления никуда не отправляются.</summary>
public sealed class NoOrderRealtime : IOrderRealtime
{
    public Task MessageAddedAsync(MessageResponse message, Guid companyUserId, Guid bloggerUserId, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task OrderChangedAsync(Guid orderId, Guid companyUserId, Guid bloggerUserId, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
