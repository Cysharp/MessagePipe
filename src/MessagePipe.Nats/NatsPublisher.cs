namespace MessagePipe.Nats;

public sealed class NatsPublisher<TKey, TMessage> : IDistributedPublisher<TKey, TMessage>
{
    readonly NatsConnectionFactory connectionFactory;

    public NatsPublisher(
        NatsConnectionFactory connectionFactory)
    {
        this.connectionFactory = connectionFactory;
    }

    public async ValueTask PublishAsync(TKey key, TMessage message, CancellationToken cancellationToken = new CancellationToken())
    {
        var subject = key?.ToString() ?? throw new ArgumentNullException(nameof(key));

        var connection = await connectionFactory.GetConnectionAsync().ConfigureAwait(false);
        await connection.PublishAsync(subject, message, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
