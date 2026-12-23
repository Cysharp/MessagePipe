using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using NATS.Client.Core;
using Xunit;

namespace MessagePipe.Nats.Tests;

public class NatsPubSub
{
    [Theory]
    [MemberData(nameof(BasicTestData))]
    public async Task Basic<T>(IEnumerable<T> items)
    {
        var provider = TestHelper.BuildNatsServiceProvider();
        var p = provider.GetRequiredService<IDistributedPublisher<string, T>>();
        var s = provider.GetRequiredService<IDistributedSubscriber<string, T>>();

        AutoResetEvent autoResetEvent = new AutoResetEvent(false);
        autoResetEvent.Reset();
        List<T> results = new();
        var natsKey = Guid.NewGuid().ToString("N");

        await using var d = await s.SubscribeAsync(natsKey, x =>
        {
            results.Add(x);

            if (results.Count == items.Count())
                autoResetEvent.Set();
        });

        foreach (var item in items)
        {
            await p.PublishAsync(natsKey, item);
        }

        var waitResult = autoResetEvent.WaitOne(5000);

        Assert.True(waitResult, "Timeout");
        Assert.Equal(items.ToArray(), results.ToArray());
    }

    // Same bytes as AlterNats that was used in 1.x, different processes may use different versions.
    [Fact]
    public async Task WireFormat()
    {
        await Verify(24, "24");
        await Verify("Test:1", "\"Test:1\"");
        await Verify(new SampleClass(1, "Name1"), "{\"Id\":1,\"Name\":\"Name1\"}");
        await Verify(new SampleClass(1, null!), "{\"Id\":1}");
        await Verify(new byte[] { 1, 2, 3 }, "\"AQID\"");

        // options without serializer
        await Verify("Test:1", "\"Test:1\"", NatsOpts.Default with { Name = "test" });

        static async Task Verify<T>(T value, string expected, NatsOpts? options = null)
        {
            var provider = TestHelper.BuildNatsServiceProvider(options);
            var subject = Guid.NewGuid().ToString("N");

            await using var connection = new NatsConnection();
            await using var sub = await connection.SubscribeCoreAsync<byte[]>(subject);
            await connection.PingAsync();

            await provider.GetRequiredService<IDistributedPublisher<string, T>>().PublishAsync(subject, value);

            using var cts = new CancellationTokenSource(5000);
            var msg = await sub.Msgs.ReadAsync(cts.Token);
            Assert.Equal(expected, Encoding.UTF8.GetString(msg.Data!));
        }
    }

    [Fact]
    public async Task CustomSerializer()
    {
        var provider = TestHelper.BuildNatsServiceProvider(new NatsOpts { SerializerRegistry = new NatsUtf8Registry() });
        var subject = Guid.NewGuid().ToString("N");
        var received = Channel.CreateUnbounded<string>();

        await using var d = await provider.GetRequiredService<IDistributedSubscriber<string, string>>().SubscribeAsync(subject, x => { received.Writer.TryWrite(x); });
        await provider.GetRequiredService<IDistributedPublisher<string, string>>().PublishAsync(subject, "raw");
        Assert.Equal("raw", await ReadAsync(received));
    }

    // Subscription continues after invalid messages, exceptions, and cancellation of the token of SubscribeAsync.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ContinueAfterError(bool isAsync)
    {
        var provider = TestHelper.BuildNatsServiceProvider();
        var p = provider.GetRequiredService<IDistributedPublisher<string, int>>();
        var s = provider.GetRequiredService<IDistributedSubscriber<string, int>>();
        var subject = Guid.NewGuid().ToString("N");
        var received = Channel.CreateUnbounded<int>();

        void Handle(int x)
        {
            if (x < 0) throw new InvalidOperationException();
            received.Writer.TryWrite(x);
        }

        using var cts = new CancellationTokenSource();
        var d = isAsync
            ? await s.SubscribeAsync(subject, async (int x, CancellationToken _) => { await Task.Yield(); Handle(x); }, cts.Token)
            : await s.SubscribeAsync(subject, (int x) => Handle(x), cts.Token);
        cts.Cancel();

        await p.PublishAsync(subject, 1);
        Assert.Equal(1, await ReadAsync(received));
        await provider.GetRequiredService<IDistributedPublisher<string, string>>().PublishAsync(subject, "not a number");
        await p.PublishAsync(subject, -1);
        await p.PublishAsync(subject, 2);
        Assert.Equal(2, await ReadAsync(received));

        await d.DisposeAsync();
        await p.PublishAsync(subject, 3);
        await Task.Delay(300);
        Assert.False(received.Reader.TryRead(out _));
    }

    // The next handler is called without waiting the previous one.
    [Fact]
    public async Task AsyncHandlersRunConcurrently()
    {
        var provider = TestHelper.BuildNatsServiceProvider();
        var p = provider.GetRequiredService<IDistributedPublisher<string, int>>();
        var s = provider.GetRequiredService<IDistributedSubscriber<string, int>>();
        var subject = Guid.NewGuid().ToString("N");
        var received = Channel.CreateUnbounded<int>();
        var second = new TaskCompletionSource();

        await using var d = await s.SubscribeAsync(subject, async (int x, CancellationToken _) =>
        {
            if (x == 1) await second.Task;
            if (x == 2) second.TrySetResult();
            received.Writer.TryWrite(x);
        });

        await p.PublishAsync(subject, 1);
        await p.PublishAsync(subject, 2);
        Assert.Equal(new[] { 1, 2 }, new[] { await ReadAsync(received), await ReadAsync(received) }.OrderBy(x => x));
    }

    static async Task<T> ReadAsync<T>(Channel<T> channel)
    {
        using var cts = new CancellationTokenSource(5000);
        return await channel.Reader.ReadAsync(cts.Token);
    }

    static readonly int[] seed1 = { 24, 45, 99, 41, 98, 7, 81, 8, 26, 56 };

    public static object[][] BasicTestData()
    {
        return new[]
        {
            new object[] { seed1 },
            new object[] { seed1.Select(x => $"Test:{x}") },
            new object[] { seed1.Select(x => new SampleClass(x, $"Name{x}")) }
        };
    }
}

public class SampleClass : IEquatable<SampleClass>
{
    public int Id { get; set; }
    public string Name { get; set; }

    public SampleClass(int id, string name)
    {
        Id = id;
        Name = name;
    }

    public bool Equals(SampleClass? other)
    {
        if (ReferenceEquals(null, other))
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return Id == other.Id && Name == other.Name;
    }

    public override bool Equals(object? obj)
    {
        if (ReferenceEquals(null, obj))
        {
            return false;
        }

        if (ReferenceEquals(this, obj))
        {
            return true;
        }

        if (obj.GetType() != GetType())
        {
            return false;
        }

        return Equals((SampleClass)obj);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Id, Name);
    }

    public override string ToString()
    {
        return $"{Id}-{Name}";
    }
}

public static class TestHelper
{
    public static IServiceProvider BuildNatsServiceProvider(NatsOpts? options = null)
    {
        var sc = new ServiceCollection();
        sc.AddMessagePipe().AddNats(options == null ? new NatsConnectionFactory() : new NatsConnectionFactory(options));
        return sc.BuildServiceProvider();
    }
}

public class NatsUtf8Registry : INatsSerializerRegistry
{
    public INatsSerialize<T> GetSerializer<T>() => NatsUtf8PrimitivesSerializer<T>.Default;

    public INatsDeserialize<T> GetDeserializer<T>() => NatsUtf8PrimitivesSerializer<T>.Default;
}
