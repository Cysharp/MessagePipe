using MessagePack;
using MessagePipe.Interprocess.Internal;
using System;
using System.Buffers;
using System.Runtime.CompilerServices;

namespace MessagePipe.Interprocess
{
    public interface IInterprocessKey : IEquatable<IInterprocessKey>
    {
        ReadOnlyMemory<byte> KeyMemory { get; }
    }

    public interface IInterprocessValue
    {
        ReadOnlyMemory<byte> ValueMemory { get; }
    }

    internal sealed class InterprocessMessage : IInterprocessKey, IInterprocessValue
    {
        readonly byte[] buffer;
        readonly int keyIndex;
        readonly int keyOffset;
        readonly int hashCode;

        public MessageType MessageType { get; }

        public InterprocessMessage(MessageType messageType, byte[] buffer, int keyIndex, int keyOffset)
        {
            this.MessageType = messageType;
            this.buffer = buffer;
            this.keyIndex = keyIndex;
            this.keyOffset = keyOffset;
            this.hashCode = CalcHashCode();
        }

        public ReadOnlyMemory<byte> KeyMemory => buffer.AsMemory(keyIndex, keyOffset - keyIndex);
        public ReadOnlyMemory<byte> ValueMemory => buffer.AsMemory(keyOffset, buffer.Length - keyOffset);

        public bool Equals(IInterprocessKey? other)
        {
            if (other == null) return false;
            return KeyMemory.Span.SequenceEqual(other.KeyMemory.Span);
        }

        public override int GetHashCode()
        {
            return hashCode;
        }

        int CalcHashCode()
        {
            // FNV1A32
            var obj = buffer;
            uint hash = 2166136261;
            for (int i = keyIndex; i < keyOffset; i++)
            {
                hash = unchecked((obj[i] ^ hash) * 16777619);
            }

            return unchecked((int)hash);
        }
    }

    internal enum MessageType : byte
    {
        PubSub = 1,
        RemoteRequest = 2,
        RemoteResponse = 3,
        RemoteError = 4,
    }

    internal static class MessageBuilder
    {
        // Message Frame-----
        // Length: int32(4), without self(MsgPack Body Only)
        // Body(PubSub): MessagePack Array[3](Type(byte), key, message)
        // Body(Reques): MessagePack Array[3](Type(byte), RequestHeader, request)
        // Body(Respon): MessagePack Array[3](Type(byte), messageId:int, response)
        // Body(RError): MessagePack Array[3](Type(byte), messageId:int, error:string)

        public static IInterprocessKey CreateKey<TKey>(TKey key, MessagePackSerializerOptions options)
        {
            var bytes = MessagePackSerializer.Serialize(key, options);
            return new InterprocessMessage(MessageType.PubSub, bytes, 0, bytes.Length);
        }

        public static byte[] BuildPubSubMessage<TKey, TMessaege>(TKey key, TMessaege message, MessagePackSerializerOptions options)
        {
            using (var bufferWriter = new ArrayPoolBufferWriter())
            {
                ThrowIfNotSupported(options);
                WriteMessageType(bufferWriter, MessageType.PubSub);
                MessagePackSerializer.Serialize(bufferWriter, key, options);
                MessagePackSerializer.Serialize(bufferWriter, message, options);
                return ToFrame(bufferWriter);
            }
        }

        public static byte[] BuildRemoteRequestMessage<TRequest>(Type requestType, Type responseType, int messageId, TRequest message, MessagePackSerializerOptions options)
        {
            using (var bufferWriter = new ArrayPoolBufferWriter())
            {
                ThrowIfNotSupported(options);
                WriteMessageType(bufferWriter, MessageType.RemoteRequest);
                new RequestHeader(messageId, requestType.FullName!, responseType.FullName!).WriteTo(bufferWriter);
                MessagePackSerializer.Serialize(bufferWriter, message, options);
                return ToFrame(bufferWriter);
            }
        }

        public static byte[] BuildRemoteResponseMessage(int messageId, Type responseType, object message, MessagePackSerializerOptions options)
        {
            using (var bufferWriter = new ArrayPoolBufferWriter())
            {
                ThrowIfNotSupported(options);
                WriteMessageType(bufferWriter, MessageType.RemoteResponse);
                WriteMessageId(bufferWriter, messageId);
                MessagePackSerializer.Serialize(responseType, bufferWriter, message, options);
                return ToFrame(bufferWriter);
            }
        }

        public static byte[] BuildRemoteResponseError(int messageId, string exception, MessagePackSerializerOptions options)
        {
            using (var bufferWriter = new ArrayPoolBufferWriter())
            {
                ThrowIfNotSupported(options);
                WriteMessageType(bufferWriter, MessageType.RemoteError);
                WriteMessageId(bufferWriter, messageId);
                MessagePackSerializer.Serialize(bufferWriter, exception, options);
                return ToFrame(bufferWriter);
            }
        }

        static void WriteMessageType(ArrayPoolBufferWriter bufferWriter, MessageType messageType)
        {
            using (var writer = new MessagePackWriter())
            {
                writer.WriteArrayHeader(3);
                writer.WriteByte((byte)messageType);
                writer.WriteTo(bufferWriter);
            }
        }

        static void WriteMessageId(ArrayPoolBufferWriter bufferWriter, int messageId)
        {
            using (var writer = new MessagePackWriter())
            {
                writer.WriteInt32(messageId);
                writer.WriteTo(bufferWriter);
            }
        }

        static byte[] ToFrame(ArrayPoolBufferWriter bufferWriter)
        {
            var finalBuffer = new byte[4 + bufferWriter.WrittenCount];
            Unsafe.WriteUnaligned(ref finalBuffer[0], bufferWriter.WrittenCount);
            bufferWriter.WrittenSpan.CopyTo(finalBuffer.AsSpan(4));
            return finalBuffer;
        }

        // The key and the message are elements of a MessagePack array, so these must be MessagePack values after the processor is applied.
        // Lz4Block and Lz4BlockArray are, but Lz4Frame and Zstandard are not.
        static void ThrowIfNotSupported(MessagePackSerializerOptions options)
        {
            if (options.MessageProcessor != null && options.MessageProcessor.DefinesMessageBoundaries)
            {
                throw new NotSupportedException("MessagePipe.Interprocess does not support the MessageProcessor that outputs non-MessagePack data. MessageProcessor:" + options.MessageProcessor.GetType().FullName);
            }
        }

        public static int FetchMessageLength(ReadOnlySpan<byte> xs)
        {
            return Unsafe.ReadUnaligned<int>(ref Unsafe.AsRef(xs[0]));
        }

        public static int ReadMessageId(ReadOnlyMemory<byte> buffer)
        {
            using (var reader = new MessagePackReader(buffer))
            {
                return reader.ReadInt32();
            }
        }

        public static InterprocessMessage ReadPubSubMessage(byte[] buffer)
        {
            using (var reader = new MessagePackReader(new ReadOnlyMemory<byte>(buffer)))
            {
                if (reader.ReadArrayHeader() != 3)
                {
                    throw new InvalidOperationException("Invalid messagepack buffer.");
                }

                var b = reader.ReadByte();
                var msgType = (MessageType)b;

                var keyIndex = (int)reader.BytesConsumed;
                reader.Skip();
                var keyOffset = (int)reader.BytesConsumed;
                reader.Skip();

                return new InterprocessMessage(msgType, buffer, keyIndex, keyOffset);
            }
        }
    }

    // (messageId:int, (reqType,resType):(string,string))

    internal sealed class RequestHeader
    {
        public int MessageId { get; }
        public string RequestType { get; }
        public string ResponseType { get; }

        public RequestHeader(int messageId, string requestType, string responseType)
        {
            MessageId = messageId;
            RequestType = requestType;
            ResponseType = responseType;
        }

        public void WriteTo(IBufferWriter<byte> bufferWriter)
        {
            using (var writer = new MessagePackWriter())
            {
                writer.WriteArrayHeader(3);
                writer.WriteInt32(MessageId);
                writer.WriteString(RequestType);
                writer.WriteString(ResponseType);
                writer.WriteTo(bufferWriter);
            }
        }

        public static RequestHeader Read(ReadOnlyMemory<byte> buffer, MessagePackSerializerOptions options)
        {
            // Header is written without compression, but MessagePipe.Interprocess 1.x(MessagePack v2/v3) compresses it together with the options.
            if (options.MessageProcessor != null && IsEnveloped(buffer.Span) && options.MessageProcessor.TryDecode(buffer.Span, out var decoded))
            {
                using (decoded)
                {
                    if (decoded.TryGetValue(out DecodedMessage.Buffer decodedBuffer))
                    {
                        return ReadCore(decodedBuffer.Sequence);
                    }
                    if (decoded.TryGetValue(out DecodedMessage.SourceSlice slice))
                    {
                        buffer = buffer.Slice(slice.Offset, slice.Length);
                    }
                }
            }

            return ReadCore(new ReadOnlySequence<byte>(buffer));
        }

        static RequestHeader ReadCore(ReadOnlySequence<byte> buffer)
        {
            using (var reader = new MessagePackReader(in buffer))
            {
                // debugging...
                var x = reader.ReadArrayHeader();
                if (x != 3) throw new MessagePackSerializationException("Array length is invalid. Length:" + x);
                var id = reader.ReadInt32();

                var req = reader.ReadString()!;
                var res = reader.ReadString()!;
                return new RequestHeader(id, req, res);
            }
        }

        // Lz4Block is ext, Lz4BlockArray is array and its first element is ext. The first element of header is always integer.
        static bool IsEnveloped(ReadOnlySpan<byte> buffer)
        {
            if (buffer.Length < 2 || buffer[0] != 147) return true; // 147 = array of 3 elements
            var code = buffer[1];
            return (199 <= code && code <= 201) || (212 <= code && code <= 216); // ext8~32, fixext1~16
        }
    }
}
