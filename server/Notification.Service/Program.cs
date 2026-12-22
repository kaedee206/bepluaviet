using FoodOrder.Contracts;
using Microsoft.AspNetCore.SignalR;
using Notification.Service;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSignalR();
builder.Services.AddHostedService<OrderEventSubscriber>();
builder.Services.AddCors(opt => opt.AddDefaultPolicy(p =>
    p.SetIsOriginAllowed(_ => true).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

var app = builder.Build();
app.UseCors();

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "notification-service" }));
app.MapHub<OrderNotificationHub>("/hubs/orders");

app.MapPost("/internal/notify", async (OrderNotificationDto notification, IHubContext<OrderNotificationHub> hub, CancellationToken ct) =>
{
    await hub.Clients.Groups(
        OrderNotificationHub.OrderGroup(notification.OrderId),
        OrderNotificationHub.AllOrdersGroup)
        .SendAsync("OrderStatusUpdated", notification, ct);

    return Results.Accepted();
});

app.Run();
