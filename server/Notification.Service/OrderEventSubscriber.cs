using System.Text;
using System.Text.Json;
using FoodOrder.Contracts;
using Microsoft.AspNetCore.SignalR;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Notification.Service;

public sealed class OrderEventSubscriber(
    IHubContext<OrderNotificationHub> hubContext,
    IConfiguration config,
    ILogger<OrderEventSubscriber> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunSubscriberLoopAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Notification subscriber disconnected. Retrying in 5s...");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task RunSubscriberLoopAsync(CancellationToken ct)
    {
        var factory = new ConnectionFactory
        {
            HostName = config["RabbitMq:Host"] ?? "localhost",
            Port = int.TryParse(config["RabbitMq:Port"], out var p) ? p : 5672,
            UserName = config["RabbitMq:Username"] ?? "guest",
            Password = config["RabbitMq:Password"] ?? "guest"
        };

        await using var connection = await factory.CreateConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);

        await channel.ExchangeDeclareAsync(MessagingConstants.OrderEventsExchange, ExchangeType.Topic, durable: true, cancellationToken: ct);
        await channel.QueueDeclareAsync(MessagingConstants.NotificationStatusQueue, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
        await channel.QueueBindAsync(MessagingConstants.NotificationStatusQueue, MessagingConstants.OrderEventsExchange, MessagingConstants.OrderStatusBindingKey, cancellationToken: ct);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            OrderStatusChangedEvent? evt;
            try
            {
                var json = Encoding.UTF8.GetString(ea.Body.Span);
                evt = JsonSerializer.Deserialize<OrderStatusChangedEvent>(json);
            }
            catch (JsonException ex)
            {
                logger.LogWarning(ex, "Skipping malformed status event");
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: ct);
                return;
            }

            if (evt is null)
            {
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: ct);
                return;
            }

            var payload = new OrderNotificationDto(
                evt.OrderId,
                evt.OrderCode,
                evt.CustomerName,
                evt.Status.ToString(),
                evt.Message,
                evt.UpdatedAt);

            // Push both to clients watching this specific order and to the global kitchen board group.
            await hubContext.Clients.Groups(
                OrderNotificationHub.OrderGroup(evt.OrderId),
                OrderNotificationHub.AllOrdersGroup)
                .SendAsync("OrderStatusUpdated", payload, ct);

            await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: ct);
            logger.LogInformation("Pushed realtime status {Status} for order {OrderCode}", evt.Status, evt.OrderCode);
        };

        await channel.BasicConsumeAsync(
            queue: MessagingConstants.NotificationStatusQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: ct);

        logger.LogInformation("Notification subscriber bound to {Exchange} ({Pattern})",
            MessagingConstants.OrderEventsExchange, MessagingConstants.OrderStatusBindingKey);

        var disconnectTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.ConnectionShutdownAsync += (_, _) =>
        {
            disconnectTcs.TrySetResult();
            return Task.CompletedTask;
        };

        await using var reg = ct.Register(() => disconnectTcs.TrySetCanceled(ct));
        await disconnectTcs.Task;
    }
}
