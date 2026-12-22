namespace FoodOrder.Contracts;

public static class MessagingConstants
{
    public const string KitchenOrderQueue = "kitchen.orders.queue";
    public const string KitchenDeadLetterExchange = "kitchen.dlx";
    public const string KitchenDeadLetterQueue = "kitchen.orders.dlq";
    public const string KitchenDeadLetterRoutingKey = "kitchen.orders.dead";

    public const string OrderEventsExchange = "order.events";
    public const string OrderStatusBindingKey = "order.status.#";
    public const string NotificationStatusQueue = "notification.order-status.queue";

    public static string StatusRoutingKey(OrderStatus status) =>
        $"order.status.{status.ToString().ToLowerInvariant()}";
}

public record OrderQueuedMessage(
    Guid OrderId,
    string OrderCode,
    string CustomerName,
    DateTime CreatedAt);

public record OrderStatusChangedEvent(
    Guid OrderId,
    string OrderCode,
    string CustomerName,
    OrderStatus Status,
    string Message,
    DateTime UpdatedAt);
