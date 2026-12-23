using MessagePack;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace MessagePipe.Interprocess.Tests
{
    // The binaries were written by MessagePipe.Interprocess 1.8.2 with MessagePack 3.1.13.
    public class WireFormatTest
    {
        static readonly MessagePackSerializerOptions Contractless = new MessagePackSerializerOptions(MessagePackFormatterFactory.Default.WithContractless());
        static readonly MessagePackSerializerOptions Lz4Block = Contractless.WithLz4Block();
        static readonly MessagePackSerializerOptions Lz4BlockArray = Contractless.WithLz4BlockArray();
        static readonly string LongText = new string('a', 200);

        static MessagePackSerializerOptions GetOptions(string name) => name == "Lz4Block" ? Lz4Block : Lz4BlockArray;

        static InterprocessMessage Read(byte[] frame)
        {
            Assert.Equal(frame.Length - 4, MessageBuilder.FetchMessageLength(frame));
            return MessageBuilder.ReadPubSubMessage(frame.Skip(4).ToArray());
        }

        [Fact]
        public void PubSub()
        {
            var v3 = "BwAAAJMBAaNmb28=";
            var frame = MessageBuilder.BuildPubSubMessage(1, "foo", Contractless);
            Assert.Equal(v3, Convert.ToBase64String(frame));

            var message = Read(frame);
            Assert.Equal(MessageType.PubSub, message.MessageType);
            Assert.True(message.Equals(MessageBuilder.CreateKey(1, Contractless)));
            Assert.Equal(MessageBuilder.CreateKey(1, Contractless).GetHashCode(), message.GetHashCode());
            Assert.Equal("foo", MessagePackSerializer.Deserialize<string>(message.ValueMemory.Span, Contractless));
        }

        [Fact]
        public void RemoteRequest()
        {
            var v3 = "JAAAAJMCk80D6KxTeXN0ZW0uSW50MzKtU3lzdGVtLlN0cmluZ80nDw==";
            var frame = MessageBuilder.BuildRemoteRequestMessage(typeof(int), typeof(string), 1000, 9999, Contractless);
            Assert.Equal(v3, Convert.ToBase64String(frame));

            var message = Read(frame);
            Assert.Equal(MessageType.RemoteRequest, message.MessageType);
            var header = RequestHeader.Read(message.KeyMemory, Contractless);
            Assert.Equal((1000, "System.Int32", "System.String"), (header.MessageId, header.RequestType, header.ResponseType));
            Assert.Equal(9999, MessagePackSerializer.Deserialize(typeof(int), message.ValueMemory.Span, Contractless));
        }

        [Fact]
        public void RemoteResponse()
        {
            var v3 = "DwAAAJMDzQPoqUVDSE86OTk5OQ==";
            var frame = MessageBuilder.BuildRemoteResponseMessage(1000, typeof(string), "ECHO:9999", Contractless);
            Assert.Equal(v3, Convert.ToBase64String(frame));

            var message = Read(frame);
            Assert.Equal(MessageType.RemoteResponse, message.MessageType);
            Assert.Equal(1000, MessageBuilder.ReadMessageId(message.KeyMemory));
        }

        [Fact]
        public void RemoteError()
        {
            var v3 = "CQAAAJMEzQPoo0VSUg==";
            var frame = MessageBuilder.BuildRemoteResponseError(1000, "ERR", Contractless);
            Assert.Equal(v3, Convert.ToBase64String(frame));
            Assert.Equal(MessageType.RemoteError, Read(frame).MessageType);
        }

        [Theory]
        [InlineData("Lz4Block", "LAAAAJMBxxJj0gAAAMo/2chhAQCvUGFhYWFhxxJj0gAAAMo/2chhAQCvUGFhYWFh")]
        [InlineData("Lz4BlockArray", "MAAAAJMBktVizMrGAAAADT/ZyGEBAK9QYWFhYWGS1WLMysYAAAANP9nIYQEAr1BhYWFhYQ==")]
        public void ReadCompressedPubSub(string compression, string v3)
        {
            var options = GetOptions(compression);
            foreach (var frame in new[] { Convert.FromBase64String(v3), MessageBuilder.BuildPubSubMessage(LongText, LongText, options) })
            {
                var message = Read(frame);
                Assert.Equal(LongText, MessagePackSerializer.Deserialize<string>(message.KeyMemory.Span, options));
                Assert.Equal(LongText, MessagePackSerializer.Deserialize<string>(message.ValueMemory.Span, options));
            }
        }

        // v3 compresses the header, v4 does not.
        [Theory]
        [InlineData("Lz4Block", "xgAAAJMCx6xj0gAAARPzBpPNA+iuU3lzdGVtLkludDMyW13Z/hAA8QdDb2xsZWN0aW9ucy5HZW5lcmljLkRpEQBzYXJ5YDJbWykAg1N0cmluZywgDwDwDVByaXZhdGUuQ29yZUxpYiwgVmVyc2lvbj04LjACAP8lLCBDdWx0dXJlPW5ldXRyYWwsIFB1YmxpY0tleVRva2VuPTdjZWM4NWQ3YmVhNzc5OGVdLGsAU1A5OGVdXccSY9IAAADKP9nIYQEAr1BhYWFhYQ==")]
        [InlineData("Lz4BlockArray", "zAAAAJMCkscDYs0BE8YAAACn8waTzQPorlN5c3RlbS5JbnQzMltd2f4QAPEHQ29sbGVjdGlvbnMuR2VuZXJpYy5EaREAc2FyeWAyW1spAINTdHJpbmcsIA8A8A1Qcml2YXRlLkNvcmVMaWIsIFZlcnNpb249OC4wAgD/JSwgQ3VsdHVyZT1uZXV0cmFsLCBQdWJsaWNLZXlUb2tlbj03Y2VjODVkN2JlYTc3OThlXSxrAFNQOThlXV2S1WLMysYAAAANP9nIYQEAr1BhYWFhYQ==")]
        public void ReadCompressedRemoteRequest(string compression, string v3)
        {
            var options = GetOptions(compression);
            foreach (var frame in new[] { Convert.FromBase64String(v3), MessageBuilder.BuildRemoteRequestMessage(typeof(int[]), typeof(Dictionary<string, string>), 1000, LongText, options) })
            {
                var message = Read(frame);
                var header = RequestHeader.Read(message.KeyMemory, options);
                Assert.Equal(1000, header.MessageId);
                Assert.Equal("System.Int32[]", header.RequestType);
                Assert.StartsWith("System.Collections.Generic.Dictionary`2[[System.String", header.ResponseType);
                Assert.Equal(LongText, MessagePackSerializer.Deserialize<string>(message.ValueMemory.Span, options));
            }
        }

        [Fact]
        public void NonMessagePackProcessorIsNotSupported()
        {
            Assert.Throws<NotSupportedException>(() => MessageBuilder.BuildPubSubMessage(1, "foo", Contractless.WithLz4Frame()));
        }

        [Fact]
        public void InvalidHeader()
        {
            Assert.Throws<MessagePackSerializationException>(() => RequestHeader.Read(new byte[] { 146, 1, 160 }, Contractless));
        }
    }
}
