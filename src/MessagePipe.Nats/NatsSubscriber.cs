using Microsoft.Extensions.Logging;
using NATS.Client.Core;

namespace MessagePipe.Nats;

public sealed class NatsSubscriber<TKey, TMessage> : IDistributedSubscriber<TKey, TMessage>
{
    readonly NatsConnectionFactory connectionFactory;
    readonly FilterAttachedMessageHandlerFactory messageHandlerFactory;
    readonly FilterAttachedAsyncMessageHandlerFactory asyncMessageHandlerFactory;

    public NatsSubscriber(
        NatsConnectionFactory connectionFactory,
        FilterAttachedMessageHandlerFactory messageHandlerFactory,
        FilterAttachedAsyncMessageHandlerFactory asyncMessageHandlerFactory)
    {
        this.connectionFactory = connectionFactory;
        this.messageHandlerFactory = messageHandlerFactory;
        this.asyncMessageHandlerFactory = asyncMessageHandlerFactory;
    }

    public ValueTask<IAsyncDisposable> SubscribeAsync(
        TKey key,
        IMessageHandler<TMessage> handler,
        CancellationToken cancellationToken = new())
    {
        return SubscribeAsync(key, handler, Array.Empty<MessageHandlerFilter<TMessage>>(), cancellationToken);
    }

    public async ValueTask<IAsyncDisposable> SubscribeAsync(
        TKey key,
        IMessageHandler<TMessage> handler,
        MessageHandlerFilter<TMessage>[] filters,
        CancellationToken cancellationToken = new())
    {
        cancellationToken.ThrowIfCancellationRequested();
        var subject = key?.ToString() ?? throw new ArgumentNullException(nameof(key));

        handler = messageHandlerFactory.CreateMessageHandler(handler, filters); // with filter

        return await SubscribeCoreAsync(subject, (message, logger) =>
        {
            try
            {
                handler.Handle(message);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error occured during handle message.");
            }
        }).ConfigureAwait(false);
    }

    public ValueTask<IAsyncDisposable> SubscribeAsync(
        TKey key,
        IAsyncMessageHandler<TMessage> handler,
        CancellationToken cancellationToken = new())
    {
        return SubscribeAsync(key, handler, Array.Empty<AsyncMessageHandlerFilter<TMessage>>(), cancellationToken);
    }

    public async ValueTask<IAsyncDisposable> SubscribeAsync(
        TKey key,
        IAsyncMessageHandler<TMessage> handler,
        AsyncMessageHandlerFilter<TMessage>[] filters,
        CancellationToken cancellationToken = new())
    {
        cancellationToken.ThrowIfCancellationRequested();
        var subject = key?.ToString() ?? throw new ArgumentNullException(nameof(key));

        handler = asyncMessageHandlerFactory.CreateAsyncMessageHandler(handler, filters); // with filter

        // does not wait the previous message, handlers run concurrently.
        return await SubscribeCoreAsync(subject, async (message, logger) =>
        {
            try
            {
                await handler.HandleAsync(message, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error occured during handle message.");
            }
        }).ConfigureAwait(false);
    }

    async ValueTask<IAsyncDisposable> SubscribeCoreAsync(string subject, Action<TMessage, ILogger> onMessage)
    {
        var connection = await connectionFactory.GetConnectionAsync().ConfigureAwait(false);
        var logger = connection.Opts.LoggerFactory.CreateLogger<NatsSubscriber<TKey, TMessage>>();

        // NOTE: don't pass the CancellationToken of SubscribeAsync, NATS.Net ends the subscription when it is canceled.
        var natsSubscription = await connection.SubscribeCoreAsync<TMessage>(subject).ConfigureAwait(false);

        var subscription = new Subscription(natsSubscription);
        _ = Task.Run(() => subscription.RunReceiveLoopAsync(onMessage, logger));
        return subscription;
    }

    sealed class Subscription : IAsyncDisposable
    {
        readonly INatsSub<TMessage> subscription;
        volatile bool isDisposed;

        public Subscription(INatsSub<TMessage> subscription)
        {
            this.subscription = subscription;
        }

        // Completes when the subscription or the connection is disposed.
        public async Task RunReceiveLoopAsync(Action<TMessage, ILogger> onMessage, ILogger logger)
        {
            try
            {
                await foreach (var message in subscription.Msgs.ReadAllAsync().ConfigureAwait(false))
                {
                    if (isDisposed) return;

                    if (message.Error != null)
                    {
                        logger.LogError(message.Error, "Deserialize error during receive subscribed message. Type:{Type}", typeof(TMessage).Name);
                        continue;
                    }

                    onMessage(message.Data!, logger);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error occured in the receive loop, subscription is terminated.");
            }
        }

        public ValueTask DisposeAsync()
        {
            isDisposed = true;
            return subscription.DisposeAsync();
        }
    }
}
