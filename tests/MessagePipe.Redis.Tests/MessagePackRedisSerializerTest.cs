using System;
using MessagePack;
using Xunit;

namespace MessagePipe.Redis.Tests
{
    // does not require redis
    public class MessagePackRedisSerializerTest
    {
        public class NoAttribute
        {
            public int X { get; set; }
            public string Y { get; set; }
        }

        [Fact]
        public void Contractless()
        {
            var serializer = new MessagePackRedisSerializer();

            var bin = serializer.Serialize(new NoAttribute { X = 1, Y = "foo" });
            // map { "X": 1, "Y": "foo" }, same as ContractlessStandardResolver of MessagePack v2/v3
            Assert.Equal(new byte[] { 130, 161, 88, 1, 161, 89, 163, 102, 111, 111 }, bin);

            var value = serializer.Deserialize<NoAttribute>(bin);
            Assert.Equal(1, value.X);
            Assert.Equal("foo", value.Y);
        }

        [Fact]
        public void ByteArrayIsRaw()
        {
            var bin = new byte[] { 1, 2, 3 };
            Assert.Same(bin, new MessagePackRedisSerializer().Serialize(bin));
        }

        [Fact]
        public void CustomOptions()
        {
            var serializer = new MessagePackRedisSerializer(MessagePackSerializerOptions.Default);
            Assert.Equal(100, serializer.Deserialize<int>(serializer.Serialize(100)));
            Assert.ThrowsAny<Exception>(() => serializer.Serialize(new NoAttribute()));
        }
    }
}
