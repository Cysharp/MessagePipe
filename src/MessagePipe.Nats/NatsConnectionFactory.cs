using NATS.Client.Core;
using NATS.Client.Serializers.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MessagePipe.Nats;

public class NatsConnectionFactory
{
    // Same format as the default of AlterNats that was used before, to communicate with the previous versions.
    static readonly INatsSerializerRegistry jsonSerializerRegistry = new NatsJsonContextOptionsSerializerRegistry(
        new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull });

    readonly Lazy<NatsConnection> connection;

    public NatsConnectionFactory() : this(NatsOpts.Default) { }

    /// <summary>
    /// Create with the options. When SerializerRegistry is not changed from the default of NATS.Net, JSON is used.
    /// </summary>
    public NatsConnectionFactory(NatsOpts options)
    {
        // The default of NATS.Net does not support user defined types.
        if (ReferenceEquals(options.SerializerRegistry, NatsOpts.Default.SerializerRegistry))
        {
            options = options with { SerializerRegistry = jsonSerializerRegistry };
        }

        this.connection = new Lazy<NatsConnection>(() => new NatsConnection(options));
    }

    public async ValueTask<NatsConnection> GetConnectionAsync()
    {
        var connection = this.connection.Value;

        if (connection.ConnectionState == NatsConnectionState.Closed)
        {
            await connection.ConnectAsync().ConfigureAwait(false);
        }

        return connection;
    }
}
