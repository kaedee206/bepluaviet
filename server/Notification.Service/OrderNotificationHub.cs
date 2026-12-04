using Microsoft.AspNetCore.SignalR;

namespace Notification.Service;

public class OrderNotificationHub : Hub
{
    public const string AllOrdersGroup = "all-orders";

    public static string OrderGroup(Guid orderId) => $"order:{orderId}";

    public Task JoinOrder(string orderId)
    {
        if (!Guid.TryParse(orderId, out var parsed))
            return Task.CompletedTask;

        return Groups.AddToGroupAsync(Context.ConnectionId, OrderGroup(parsed));
    }

    public Task LeaveOrder(string orderId)
    {
        if (!Guid.TryParse(orderId, out var parsed))
            return Task.CompletedTask;

        return Groups.RemoveFromGroupAsync(Context.ConnectionId, OrderGroup(parsed));
    }

    public Task JoinAllOrders() =>
        Groups.AddToGroupAsync(Context.ConnectionId, AllOrdersGroup);
}
