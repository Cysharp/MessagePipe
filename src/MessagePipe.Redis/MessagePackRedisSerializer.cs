using MessagePack;

namespace MessagePipe.Redis
{
    public sealed class MessagePackRedisSerializer : IRedisSerializer
    {
        // options hold the cache of formatters, share it.
        static readonly MessagePackSerializerOptions DefaultOptions = new MessagePackSerializerOptions(MessagePackFormatterFactory.Default.WithContractless());

        readonly MessagePackSerializerOptions options;

        public MessagePackRedisSerializer()
        {
            options = DefaultOptions;
        }

        public MessagePackRedisSerializer(MessagePackSerializerOptions options)
        {
            this.options = options;
        }

        public byte[] Serialize<T>(T value)
        {
            if (value is byte[] xs) return xs;
            return MessagePackSerializer.Serialize<T>(value, options);
        }

        public T Deserialize<T>(byte[] value)
        {
            return MessagePackSerializer.Deserialize<T>(value, options);
        }
    }
}