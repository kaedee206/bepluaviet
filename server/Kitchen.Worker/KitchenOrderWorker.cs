using System.Text;
using System.Text.Json;
using FoodOrder.Contracts;
using FoodOrder.Data;
using FoodOrder.Data.Entities;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Kitchen.Worker;

public sealed class KitchenOrderWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration config,
    ILogger<KitchenOrderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunConsumerLoopAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Kitchen worker connection interrupted. Retrying in 5s...");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task RunConsumerLoopAsync(CancellationToken ct)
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

        await channel.ExchangeDeclareAsync(MessagingConstants.KitchenDeadLetterExchange, ExchangeType.Direct, durable: true, cancellationToken: ct);
        await channel.QueueDeclareAsync(MessagingConstants.KitchenDeadLetterQueue, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
        await channel.QueueBindAsync(MessagingConstants.KitchenDeadLetterQueue, MessagingConstants.KitchenDeadLetterExchange, MessagingConstants.KitchenDeadLetterRoutingKey, cancellationToken: ct);

        var queueArgs = new Dictionary<string, object?>
        {
            ["x-dead-letter-exchange"] = MessagingConstants.KitchenDeadLetterExchange,
            ["x-dead-letter-routing-key"] = MessagingConstants.KitchenDeadLetterRoutingKey
        };

        await channel.QueueDeclareAsync(MessagingConstants.KitchenOrderQueue, durable: true, exclusive: false, autoDelete: false, arguments: queueArgs, cancellationToken: ct);
        await channel.ExchangeDeclareAsync(MessagingConstants.OrderEventsExchange, ExchangeType.Topic, durable: true, cancellationToken: ct);

        // Prefetch 1 with manual ACK enforces sequential FIFO processing per worker and prevents message loss on crash.
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false, cancellationToken: ct);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            OrderQueuedMessage? message;
            try
            {
                var json = Encoding.UTF8.GetString(ea.Body.Span);
                message = JsonSerializer.Deserialize<OrderQueuedMessage>(json);
            }
            catch (JsonException ex)
            {
                logger.LogWarning(ex, "Invalid order payload, routing to DLQ");
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: ct);
                return;
            }

            if (message is null)
            {
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: ct);
                return;
            }

            try
            {
                await ProcessOrderAsync(channel, message, ct);
                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: true, cancellationToken: CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed processing order {OrderCode}, requeuing", message.OrderCode);
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: true, cancellationToken: ct);
            }
        };

        await channel.BasicConsumeAsync(
            queue: MessagingConstants.KitchenOrderQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: ct);

        logger.LogInformation("Kitchen worker listening on {Queue}", MessagingConstants.KitchenOrderQueue);

        var disconnectTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.ConnectionShutdownAsync += (_, _) =>
        {
            disconnectTcs.TrySetResult();
            return Task.CompletedTask;
        };

        await using var reg = ct.Register(() => disconnectTcs.TrySetCanceled(ct));
        await disconnectTcs.Task;
    }

    private async Task ProcessOrderAsync(IChannel channel, OrderQueuedMessage message, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var order = await db.Orders
            .Include(o => o.Items)
                .ThenInclude(i => i.MenuItem)
            .FirstOrDefaultAsync(o => o.Id == message.OrderId, ct);

        if (order is null)
        {
            logger.LogWarning("Order {OrderId} not found in database, skipping", message.OrderId);
            return;
        }

        // Skip orders cancelled by the customer while still waiting in the queue.
        if (order.Status != OrderStatus.Pending)
        {
            logger.LogInformation("Order {OrderCode} is already {Status}, skipping", order.OrderCode, order.Status);
            return;
        }

        var startedAt = DateTime.UtcNow;
        order.Status = OrderStatus.Preparing;
        order.UpdatedAt = startedAt;
        db.OrderStatusHistories.Add(new OrderStatusHistory
        {
            Id = Guid.NewGuid(),
            OrderId = order.Id,
            Status = OrderStatus.Preparing,
            Note = "Kitchen started preparing",
            ChangedAt = startedAt
        });
        await db.SaveChangesAsync(ct);

        await PublishStatusChangedAsync(
            channel,
            new OrderStatusChangedEvent(order.Id, order.OrderCode, order.CustomerName, OrderStatus.Preparing, "Kitchen started preparing", startedAt),
            ct);

        var minPrep = int.TryParse(config["Kitchen:MinPrepSeconds"], out var minVal) ? minVal : 3;
        var maxPrep = int.TryParse(config["Kitchen:MaxPrepSeconds"], out var maxVal) ? maxVal : 10;
        var rawPrep = order.Items.Sum(i => i.MenuItem.PrepTimeSeconds);
        var prepSeconds = Math.Clamp(rawPrep, minPrep, maxPrep);

        logger.LogInformation("Preparing order {OrderCode} ({Seconds}s)", order.OrderCode, prepSeconds);
        await Task.Delay(TimeSpan.FromSeconds(prepSeconds), ct);

        var completedAt = DateTime.UtcNow;
        order.Status = OrderStatus.Ready;
        order.UpdatedAt = completedAt;
        db.OrderStatusHistories.Add(new OrderStatusHistory
        {
            Id = Guid.NewGuid(),
            OrderId = order.Id,
            Status = OrderStatus.Ready,
            Note = "Order is ready",
            ChangedAt = completedAt
        });
        await db.SaveChangesAsync(ct);

        await PublishStatusChangedAsync(
            channel,
            new OrderStatusChangedEvent(order.Id, order.OrderCode, order.CustomerName, OrderStatus.Ready, "Order is ready", completedAt),
            ct);

        logger.LogInformation("Order {OrderCode} is Ready", order.OrderCode);
    }

    private async Task PublishStatusChangedAsync(IChannel channel, OrderStatusChangedEvent evt, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(evt));
        var routingKey = MessagingConstants.StatusRoutingKey(evt.Status);
        var props = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/json"
        };

        await channel.BasicPublishAsync(
            exchange: MessagingConstants.OrderEventsExchange,
            routingKey: routingKey,
            mandatory: false,
            basicProperties: props,
            body: body,
            cancellationToken: ct);

        logger.LogInformation("Published {RoutingKey} for order {OrderCode}", routingKey, evt.OrderCode);
    }
}
