using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using PromoBirzha.Api.Auth;
using PromoBirzha.Application.Abstractions;
using PromoBirzha.Application.Orders;
using PromoBirzha.Domain.Users;
using PromoBirzha.Infrastructure.Identity;

namespace PromoBirzha.Api.Orders;

/// <summary>
/// Обновления заказов в реальном времени. Каждый подключившийся сразу слушает свои заказы
/// (группа user:{id}: «заказ изменился»). Открыв заказ, клиент вызывает Watch и получает новые сообщения
/// (группа order:{id}). Права проверяются при Watch так же, как в REST: чужой заказ — отказ.
/// События: <c>orderChanged</c> (orderId) и <c>messageAdded</c> (MessageResponse).
/// </summary>
[Authorize]
public sealed class OrderHub(IOrderChatService chat) : Hub
{
    public const string Path = "/hubs/orders";

    public static string UserGroup(Guid userId) => $"user:{userId:N}";

    public static string OrderGroup(Guid orderId) => $"order:{orderId:N}";

    public override async Task OnConnectedAsync()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(Context.User!.GetUserId()));
        await base.OnConnectedAsync();
    }

    /// <summary>Подписаться на переписку заказа. false — заказа нет или он чужой.</summary>
    public async Task<bool> Watch(Guid orderId)
    {
        var user = Context.User!;
        var isStaff = (user.IsInRole(Roles.Admin) || user.IsInRole(Roles.Moderator))
            && user.HasClaim(AccessTokenIssuer.AuthMethodClaim, AuthMethods.MultiFactor);
        if (!await chat.CanWatchAsync(user.GetUserId(), isStaff, orderId, Context.ConnectionAborted))
        {
            return false;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, OrderGroup(orderId));
        return true;
    }

    public Task Unwatch(Guid orderId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, OrderGroup(orderId));
}

/// <summary>Доставка обновлений заказов и уведомлений через SignalR.</summary>
internal sealed class HubOrderRealtime(IHubContext<OrderHub> hub) : IOrderRealtime, PromoBirzha.Application.Notifications.INotificationRealtime
{
    public Task NotificationAddedAsync(Guid userId, PromoBirzha.Application.Notifications.NotificationResponse notification, CancellationToken cancellationToken) =>
        hub.Clients.Group(OrderHub.UserGroup(userId)).SendAsync("notificationAdded", notification, cancellationToken);

    public Task MessageAddedAsync(MessageResponse message, Guid companyUserId, Guid bloggerUserId, CancellationToken cancellationToken) =>
        Task.WhenAll(
            hub.Clients.Group(OrderHub.OrderGroup(message.OrderId)).SendAsync("messageAdded", message, cancellationToken),
            hub.Clients.Groups(OrderHub.UserGroup(companyUserId), OrderHub.UserGroup(bloggerUserId))
                .SendAsync("orderChanged", message.OrderId, cancellationToken));

    public Task OrderChangedAsync(Guid orderId, Guid companyUserId, Guid bloggerUserId, CancellationToken cancellationToken) =>
        hub.Clients.Groups(OrderHub.UserGroup(companyUserId), OrderHub.UserGroup(bloggerUserId), OrderHub.OrderGroup(orderId))
            .SendAsync("orderChanged", orderId, cancellationToken);
}
