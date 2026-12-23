using System;

namespace MessagePipe.Interprocess.Internal
{
    // Stream(TCP, NamedPipe) does not keep the boundary of messages,
    // a single read can return a part of a message(even a part of the length header) or multiple messages.
    internal sealed class MessageStreamReader
    {
        const int HeaderLength = 4;

        byte[] buffer = new byte[65536];
        int offset; // start of unread data
        int count;  // length of unread data

        // Region to receive, available after TryRead returned false.
        public byte[] Buffer => buffer;
        public int WriteOffset => offset + count;
        public int WriteLength => buffer.Length - offset - count;

        public void Advance(int length)
        {
            count += length;
        }

        public bool TryRead(out byte[] message)
        {
            var required = HeaderLength;
            if (count >= HeaderLength)
            {
                var messageLength = MessageBuilder.FetchMessageLength(buffer.AsSpan(offset, HeaderLength));
                if (messageLength < 0 || messageLength > int.MaxValue - HeaderLength)
                {
                    throw new InvalidOperationException("Receive invalid message size.");
                }

                required = messageLength + HeaderLength;
                if (count >= required)
                {
                    message = buffer.AsSpan(offset + HeaderLength, messageLength).ToArray();
                    offset += required;
                    count -= required;
                    return true;
                }
            }

            EnsureCapacity(required);
            message = Array.Empty<byte>();
            return false;
        }

        void EnsureCapacity(int required)
        {
            // Unread data is smaller than a message, move it to the head to receive as much as possible at once.
            var destination = (buffer.Length < required) ? new byte[required] : buffer;
            if (count != 0 && (offset != 0 || destination != buffer))
            {
                System.Buffer.BlockCopy(buffer, offset, destination, 0, count);
            }
            buffer = destination;
            offset = 0;
        }
    }
}
