using FoodOrder.Contracts;
using FoodOrder.Data;
using FoodOrder.Data.Entities;
using Microsoft.EntityFrameworkCore;
using FoodOrder.OrderApi;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("Missing ConnectionStrings:Default");

builder.Services.AddDbContext<AppDbContext>(opt => opt.UseNpgsql(connectionString));
builder.Services.AddSingleton<OrderQueuePublisher>();
builder.Services.AddCors(opt => opt.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
app.UseCors();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");

    for (var attempt = 1; attempt <= 5; attempt++)
    {
        try
        {
            await MenuSeeder.InitializeAsync(db);
            break;
        }
        catch (Exception ex) when (attempt < 5)
        {
            logger.LogWarning(ex, "Database not ready (attempt {Attempt}/5). Retrying...", attempt);
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }
}

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "order-api" }));

app.MapGet("/menu", async (string? category, bool? availableOnly, AppDbContext db, CancellationToken ct) =>
{
    var query = db.MenuItems.AsNoTracking().AsQueryable();

    if (!string.IsNullOrWhiteSpace(category))
        query = query.Where(m => m.Category.ToLower() == category.Trim().ToLower());

    if (availableOnly == true)
        query = query.Where(m => m.IsAvailable);

    var items = await query
        .OrderBy(m => m.Category)
        .ThenBy(m => m.Name)
        .Select(m => new MenuItemDto(m.Id, m.Name, m.Description, m.Category, m.Price, m.PrepTimeSeconds, m.IsAvailable))
        .ToListAsync(ct);

    return Results.Ok(items);
});

app.MapPost("/orders", async (CreateOrderRequest request, AppDbContext db, OrderQueuePublisher queuePublisher, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.CustomerName))
        return Results.BadRequest(new { error = "CustomerName is required." });

    if (request.Items is null || request.Items.Count == 0)
        return Results.BadRequest(new { error = "Order must contain at least one item." });

    if (request.Items.Any(i => i.Quantity <= 0))
        return Results.BadRequest(new { error = "Item quantity must be greater than zero." });

    var groupedItems = request.Items
        .GroupBy(i => i.MenuItemId)
        .Select(g => new { MenuItemId = g.Key, Quantity = g.Sum(x => x.Quantity) })
        .ToList();

    var menuIds = groupedItems.Select(x => x.MenuItemId).ToList();
    var menuMap = await db.MenuItems
        .AsNoTracking()
        .Where(m => menuIds.Contains(m.Id))
        .ToDictionaryAsync(m => m.Id, ct);

    foreach (var item in groupedItems)
    {
        if (!menuMap.TryGetValue(item.MenuItemId, out var menuItem))
            return Results.BadRequest(new { error = $"Menu item {item.MenuItemId} not found." });

        if (!menuItem.IsAvailable)
            return Results.BadRequest(new { error = $"Menu item '{menuItem.Name}' is currently unavailable." });
    }

    var now = DateTime.UtcNow;
    var orderId = Guid.NewGuid();
    var orderCode = $"ORD-{now:yyyyMMdd}-{orderId.ToString("N")[..6].ToUpperInvariant()}";

    var orderItems = groupedItems.Select(g =>
    {
        var menu = menuMap[g.MenuItemId];
        return new OrderItem
        {
            Id = Guid.NewGuid(),
            OrderId = orderId,
            MenuItemId = menu.Id,
            MenuItemName = menu.Name,
            Quantity = g.Quantity,
            UnitPrice = menu.Price
        };
    }).ToList();

    var order = new Order
    {
        Id = orderId,
        OrderCode = orderCode,
        CustomerName = request.CustomerName.Trim(),
        CustomerPhone = string.IsNullOrWhiteSpace(request.CustomerPhone) ? null : request.CustomerPhone.Trim(),
        Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
        Status = OrderStatus.Pending,
        TotalAmount = orderItems.Sum(i => i.UnitPrice * i.Quantity),
        CreatedAt = now,
        UpdatedAt = now,
        Items = orderItems,
        StatusHistories =
        [
            new OrderStatusHistory
            {
                Id = Guid.NewGuid(),
                OrderId = orderId,
                Status = OrderStatus.Pending,
                Note = "Order created",
                ChangedAt = now
            }
        ]
    };

    db.Orders.Add(order);
    await db.SaveChangesAsync(ct);

    await queuePublisher.EnqueueOrderAsync(
        new OrderQueuedMessage(order.Id, order.OrderCode, order.CustomerName, order.CreatedAt), ct);

    await queuePublisher.PublishStatusChangedAsync(
        new OrderStatusChangedEvent(order.Id, order.OrderCode, order.CustomerName, OrderStatus.Pending, "Order queued for kitchen", order.CreatedAt), ct);

    return Results.Created($"/orders/{order.Id}", MapToDetail(order));
});

app.MapGet("/orders", async (string? status, string? customerName, AppDbContext db, CancellationToken ct) =>
{
    var query = db.Orders.AsNoTracking().Include(o => o.Items).AsQueryable();

    if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<OrderStatus>(status, true, out var parsedStatus))
        query = query.Where(o => o.Status == parsedStatus);

    if (!string.IsNullOrWhiteSpace(customerName))
    {
        var term = customerName.Trim().ToLower();
        query = query.Where(o => o.CustomerName.ToLower().Contains(term));
    }

    var orders = await query
        .OrderByDescending(o => o.CreatedAt)
        .Select(o => new OrderSummaryDto(
            o.Id,
            o.OrderCode,
            o.CustomerName,
            o.Status.ToString(),
            o.TotalAmount,
            o.Items.Sum(i => i.Quantity),
            o.CreatedAt,
            o.UpdatedAt))
        .ToListAsync(ct);

    return Results.Ok(orders);
});

app.MapGet("/orders/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) =>
{
    var order = await db.Orders
        .AsNoTracking()
        .Include(o => o.Items)
        .Include(o => o.StatusHistories)
        .FirstOrDefaultAsync(o => o.Id == id, ct);

    return order is null ? Results.NotFound(new { error = "Order not found." }) : Results.Ok(MapToDetail(order));
});

app.MapPatch("/orders/{id:guid}/cancel", async (Guid id, AppDbContext db, OrderQueuePublisher queuePublisher, CancellationToken ct) =>
{
    var order = await db.Orders
        .Include(o => o.Items)
        .Include(o => o.StatusHistories)
        .FirstOrDefaultAsync(o => o.Id == id, ct);

    if (order is null)
        return Results.NotFound(new { error = "Order not found." });

    // Only allow cancelling orders that have not started preparing yet.
    if (order.Status != OrderStatus.Pending)
        return Results.Conflict(new { error = $"Cannot cancel order in '{order.Status}' status." });

    var now = DateTime.UtcNow;
    order.Status = OrderStatus.Cancelled;
    order.UpdatedAt = now;
    db.OrderStatusHistories.Add(new OrderStatusHistory
    {
        Id = Guid.NewGuid(),
        OrderId = order.Id,
        Status = OrderStatus.Cancelled,
        Note = "Cancelled by customer",
        ChangedAt = now
    });

    await db.SaveChangesAsync(ct);

    await queuePublisher.PublishStatusChangedAsync(
        new OrderStatusChangedEvent(order.Id, order.OrderCode, order.CustomerName, OrderStatus.Cancelled, "Cancelled by customer", now), ct);

    return Results.Ok(MapToDetail(order));
});

app.Run();

static OrderDetailDto MapToDetail(Order order) => new(
    order.Id,
    order.OrderCode,
    order.CustomerName,
    order.CustomerPhone,
    order.Note,
    order.Status.ToString(),
    order.TotalAmount,
    order.CreatedAt,
    order.UpdatedAt,
    order.Items.Select(i => new OrderItemDto(i.MenuItemId, i.MenuItemName, i.Quantity, i.UnitPrice)).ToList(),
    order.StatusHistories
        .OrderBy(h => h.ChangedAt)
        .Select(h => new OrderStatusHistoryDto(h.Status.ToString(), h.Note, h.ChangedAt))
        .ToList());
