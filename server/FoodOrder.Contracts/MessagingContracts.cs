namespace FoodOrder.Contracts;

public static class MessagingConstants
{
    public const string KitchenOrderQueue = "kitchen.orders.queue";
    public const string KitchenDeadLetterExchange = "kitchen.dlx";
    public const string KitchenDeadLetterQueue = "kitchen.orders.dlq";
    public const string KitchenDeadLetterRoutingKey = "kitchen.orders.dead";
}

public record OrderQueuedMessage(
    Guid OrderId,
    string OrderCode,
    string CustomerName,
    DateTime CreatedAt);
