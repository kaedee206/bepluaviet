namespace FoodOrder.Contracts;

public enum OrderStatus
{
    Pending,
    Preparing,
    Ready,
    Cancelled
}

public record MenuItemDto(
    Guid Id,
    string Name,
    string Description,
    string Category,
    decimal Price,
    int PrepTimeSeconds,
    bool IsAvailable);

public record CreateOrderItemRequest(Guid MenuItemId, int Quantity);

public record CreateOrderRequest(
    string CustomerName,
    string? CustomerPhone,
    string? Note,
    List<CreateOrderItemRequest> Items);

public record OrderItemDto(
    Guid MenuItemId,
    string MenuItemName,
    int Quantity,
    decimal UnitPrice);

public record OrderStatusHistoryDto(
    string Status,
    string Note,
    DateTime ChangedAt);

public record OrderSummaryDto(
    Guid Id,
    string OrderCode,
    string CustomerName,
    string Status,
    decimal TotalAmount,
    int TotalItems,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public record OrderDetailDto(
    Guid Id,
    string OrderCode,
    string CustomerName,
    string? CustomerPhone,
    string? Note,
    string Status,
    decimal TotalAmount,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    List<OrderItemDto> Items,
    List<OrderStatusHistoryDto> StatusHistories);

public record OrderNotificationDto(
    Guid OrderId,
    string OrderCode,
    string CustomerName,
    string Status,
    string Message,
    DateTime UpdatedAt);
