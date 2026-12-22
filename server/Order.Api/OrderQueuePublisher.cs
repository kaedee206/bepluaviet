using System.Text;
using System.Text.Json;
using FoodOrder.Contracts;
using RabbitMQ.Client;

namespace FoodOrder.OrderApi;

public sealed class OrderQueuePublisher(IConfiguration config, ILogger<OrderQueuePublisher> logger) : IAsyncDisposable
{
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private IConnection? _connection;

    private async Task<IConnection> GetConnectionAsync(CancellationToken ct)
    {
        if (_connection is { IsOpen: true })
            return _connection;

        await _initLock.WaitAsync(ct);
        try
        {
            if (_connection is { IsOpen: true })
                return _connection;

            var factory = new ConnectionFactory
            {
                HostName = config["RabbitMq:Host"] ?? "localhost",
                Port = int.TryParse(config["RabbitMq:Port"], out var p) ? p : 5672,
                UserName = config["RabbitMq:Username"] ?? "guest",
                Password = config["RabbitMq:Password"] ?? "guest"
            };

            _connection = await factory.CreateConnectionAsync(ct);
            await EnsureTopologyAsync(_connection, ct);
            return _connection;
        }
        finally
        {
            _initLock.Release();
        }
    }

    private static async Task EnsureTopologyAsync(IConnection connection, CancellationToken ct)
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);

        // Route rejected/malformed order messages to DLQ so poison messages never block kitchen processing.
        await channel.ExchangeDeclareAsync(MessagingConstants.KitchenDeadLetterExchange, ExchangeType.Direct, durable: true, cancellationToken: ct);
        await channel.QueueDeclareAsync(MessagingConstants.KitchenDeadLetterQueue, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
        await channel.QueueBindAsync(MessagingConstants.KitchenDeadLetterQueue, MessagingConstants.KitchenDeadLetterExchange, MessagingConstants.KitchenDeadLetterRoutingKey, cancellationToken: ct);

        var args = new Dictionary<string, object?>
        {
            ["x-dead-letter-exchange"] = MessagingConstants.KitchenDeadLetterExchange,
            ["x-dead-letter-routing-key"] = MessagingConstants.KitchenDeadLetterRoutingKey
        };

        await channel.QueueDeclareAsync(MessagingConstants.KitchenOrderQueue, durable: true, exclusive: false, autoDelete: false, arguments: args, cancellationToken: ct);
        await channel.ExchangeDeclareAsync(MessagingConstants.OrderEventsExchange, ExchangeType.Topic, durable: true, cancellationToken: ct);
    }

    public async Task EnqueueOrderAsync(OrderQueuedMessage message, CancellationToken ct = default)
    {
        var connection = await GetConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);

        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
        var props = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/json"
        };

        await channel.BasicPublishAsync(
            exchange: string.Empty,
            routingKey: MessagingConstants.KitchenOrderQueue,
            mandatory: false,
            basicProperties: props,
            body: body,
            cancellationToken: ct);

        logger.LogInformation("Queued order {OrderCode} ({OrderId}) for kitchen", message.OrderCode, message.OrderId);
    }

    public async Task PublishStatusChangedAsync(OrderStatusChangedEvent evt, CancellationToken ct = default)
    {
        var connection = await GetConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);

        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(evt));
        var routingKey = MessagingConstants.StatusRoutingKey(evt.Status);
        var props = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/json"
        };

        // Publish to topic exchange using order.status.<state> so subscribers can filter by status or subscribe to all.
        await channel.BasicPublishAsync(
            exchange: MessagingConstants.OrderEventsExchange,
            routingKey: routingKey,
            mandatory: false,
            basicProperties: props,
            body: body,
            cancellationToken: ct);

        logger.LogInformation("Published {RoutingKey} for order {OrderCode}", routingKey, evt.OrderCode);
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
            await _connection.DisposeAsync();
        _initLock.Dispose();
    }
}
