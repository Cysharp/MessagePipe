using FluentAssertions;
using MessagePack;
using MessagePipe.Interprocess.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

namespace MessagePipe.Interprocess.Tests
{
    [MessagePackObject]
    public class ConnectionTestRequest
    {
        [Key(0)]
        public int Value { get; set; }
    }

    public class ConnectionTestHandler : IAsyncRequestHandler<ConnectionTestRequest, string>
    {
        public async ValueTask<string> InvokeAsync(ConnectionTestRequest request, CancellationToken cancellationToken = default)
        {
            if (request.Value < 0) await Task.Delay(Timeout.Infinite);
            return "ECHO:" + request.Value;
        }
    }

    [MessagePackObject]
    public class ScopeTestRequest
    {
    }

    public class ScopeTestHandler : IAsyncRequestHandler<ScopeTestRequest, int>, IDisposable
    {
        static int lastId;
        public static int DisposedCount;
        readonly int id = Interlocked.Increment(ref lastId);

        public ValueTask<int> InvokeAsync(ScopeTestRequest request, CancellationToken cancellationToken = default) => new ValueTask<int>(id);

        public void Dispose() => Interlocked.Increment(ref DisposedCount);
    }

    public class ConnectionTest
    {
        static readonly MessagePackSerializerOptions Options = new MessagePipeInterprocessTcpOptions("", 0).MessagePackSerializerOptions;
        static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

        readonly ITestOutputHelper helper;

        public ConnectionTest(ITestOutputHelper testOutputHelper)
        {
            this.helper = testOutputHelper;
        }

        static string NewPipeName() => "mp" + Guid.NewGuid().ToString("N");

        static int GetFreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        ServiceProvider Build(bool pipe, string pipeName, int port, bool? asServer, Action<MessagePipeOptions> configure = null, InstanceLifetime? lifetime = null)
        {
            var builder = new ServiceCollection().AddMessagePipe(configure ?? (_ => { }));
            void Configure(MessagePipeInterprocessOptions x)
            {
                if (lifetime != null) x.InstanceLifetime = lifetime.Value;
                x.UnhandledErrorHandler = (msg, e) => helper.WriteLine(msg + e);
            }

            if (pipe)
            {
                builder.AddNamedPipeInterprocess(pipeName, x => { x.HostAsServer = asServer; Configure(x); });
            }
            else
            {
                builder.AddTcpInterprocess("127.0.0.1", port, x => { x.HostAsServer = asServer; Configure(x); });
            }
            return builder.Services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        }

        static async Task StartHostedServices(IServiceProvider provider)
        {
            foreach (var item in provider.GetServices<IHostedService>())
            {
                await item.StartAsync(CancellationToken.None);
            }
        }

        static async Task WaitUntil(Func<bool> condition)
        {
            var end = DateTime.UtcNow + Limit;
            while (!condition() && DateTime.UtcNow < end) await Task.Delay(20);
        }

        static async Task<T> WithLimit<T>(Task<T> task)
        {
            (await Task.WhenAny(task, Task.Delay(Limit))).Should().BeSameAs(task, "must complete in the time limit");
            return await task;
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(5)]
        [InlineData(1000)]
        [InlineData(65536)]
        [InlineData(int.MaxValue)]
        public void StreamReader(int chunk)
        {
            var random = new Random(1);
            var messages = new[] { 1, 0, 3, 100, 65531, 65532, 65533, 65536, 200000, 1, 2, 30000, 30000, 30000 }
                .Select(x => { var bytes = new byte[x]; random.NextBytes(bytes); return bytes; }).ToArray();
            var stream = messages.SelectMany(x => BitConverter.GetBytes(x.Length).Concat(x)).ToArray();

            var reader = new MessageStreamReader();
            var result = new List<byte[]>();
            var position = 0;
            while (true)
            {
                while (reader.TryRead(out var message)) result.Add(message);
                if (position == stream.Length) break;

                reader.WriteLength.Should().BeGreaterThan(0);
                var length = Math.Min(Math.Min(chunk, reader.WriteLength), stream.Length - position);
                Buffer.BlockCopy(stream, position, reader.Buffer, reader.WriteOffset, length);
                reader.Advance(length);
                position += length;
            }

            result.Count.Should().Be(messages.Length);
            for (int i = 0; i < messages.Length; i++)
            {
                result[i].AsSpan().SequenceEqual(messages[i]).Should().BeTrue();
            }
        }

        [Fact]
        public void StreamReaderInvalidLength()
        {
            var reader = new MessageStreamReader();
            reader.TryRead(out _).Should().BeFalse();
            BitConverter.GetBytes(-1).CopyTo(reader.Buffer, reader.WriteOffset);
            reader.Advance(4);
            Assert.Throws<InvalidOperationException>(() => reader.TryRead(out _));
        }

        [Fact]
        public async Task TcpSplitHeader()
        {
            var port = GetFreePort();
            using var provider = Build(false, null, port, true);
            var result = new List<int>();
            await provider.GetRequiredService<IDistributedSubscriber<int, int>>().SubscribeAsync(1, x => { lock (result) result.Add(x); });

            var data = Enumerable.Range(0, 3).SelectMany(x => MessageBuilder.BuildPubSubMessage(1, x, Options)).ToArray();
            var split = data.Length / 3 + 2; // in the header of the second message

            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, port));
            await socket.SendAsync(new ArraySegment<byte>(data, 0, split), SocketFlags.None);
            await Task.Delay(300);
            await socket.SendAsync(new ArraySegment<byte>(data, split, data.Length - split), SocketFlags.None);

            await WaitUntil(() => { lock (result) return result.Count >= 3; });
            result.Should().Equal(0, 1, 2);
        }

        [Fact]
        public async Task NamedPipeMultipleMessagesInSingleRead()
        {
            var name = NewPipeName();
            using var provider = Build(true, name, 0, true);
            var result = new List<int>();
            await provider.GetRequiredService<IDistributedSubscriber<int, int>>().SubscribeAsync(1, x => { lock (result) result.Add(x); });

            var data = Enumerable.Range(0, 5).SelectMany(x => MessageBuilder.BuildPubSubMessage(1, x, Options)).ToArray();
            using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(10000);
            await client.WriteAsync(data, 0, data.Length);

            await WaitUntil(() => { lock (result) return result.Count >= 5; });
            result.Should().Equal(0, 1, 2, 3, 4);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task RequestCancel(bool pipe)
        {
            var (name, port) = (NewPipeName(), GetFreePort());
            using var server = Build(pipe, name, port, true);
            await StartHostedServices(server);
            using var client = Build(pipe, name, port, false);
            var handler = client.GetRequiredService<IRemoteRequestHandler<ConnectionTestRequest, string>>();

            using var cts = new CancellationTokenSource(300);
            var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WithLimit(handler.InvokeAsync(new ConnectionTestRequest { Value = -1 }, cts.Token).AsTask()));
            ex.CancellationToken.Should().Be(cts.Token);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => handler.InvokeAsync(new ConnectionTestRequest { Value = 1 }, cts.Token).AsTask());
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        [InlineData(false, true)]
        public async Task ConnectionClosed(bool pipe, bool whileReceivingMessage)
        {
            var (name, port) = (NewPipeName(), GetFreePort());
            var request = new byte[1000];
            var partial = new byte[] { 100, 0, 0, 0, 1 };

            TcpListener listener = null;
            NamedPipeServerStream pipeServer = null;
            if (pipe)
            {
                pipeServer = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            }
            else
            {
                listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
            }

            using var client = Build(pipe, name, port, false);
            var handler = client.GetRequiredService<IRemoteRequestHandler<ConnectionTestRequest, string>>();
            var task = handler.InvokeAsync(new ConnectionTestRequest { Value = 1 }).AsTask();

            if (pipe)
            {
                await pipeServer.WaitForConnectionAsync();
                await pipeServer.ReadAsync(request, 0, request.Length);
                if (whileReceivingMessage) await pipeServer.WriteAsync(partial, 0, partial.Length);
                await Task.Delay(200);
                pipeServer.Dispose();
            }
            else
            {
                using var socket = await listener.AcceptSocketAsync();
                await socket.ReceiveAsync(new ArraySegment<byte>(request), SocketFlags.None);
                if (whileReceivingMessage) await socket.SendAsync(new ArraySegment<byte>(partial), SocketFlags.None);
                await Task.Delay(200);
                socket.Shutdown(SocketShutdown.Both);
                listener.Stop();
            }

            await Assert.ThrowsAsync<RemoteRequestException>(() => WithLimit(task));
            // request after closed does not wait forever.
            await Assert.ThrowsAsync<RemoteRequestException>(() => WithLimit(handler.InvokeAsync(new ConnectionTestRequest { Value = 1 }).AsTask()));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ServerDisposed(bool pipe)
        {
            var (name, port) = (NewPipeName(), GetFreePort());
            var server = Build(pipe, name, port, true);
            await StartHostedServices(server);
            using var client = Build(pipe, name, port, false);
            var handler = client.GetRequiredService<IRemoteRequestHandler<ConnectionTestRequest, string>>();
            (await WithLimit(handler.InvokeAsync(new ConnectionTestRequest { Value = 1 }).AsTask())).Should().Be("ECHO:1");

            var task = handler.InvokeAsync(new ConnectionTestRequest { Value = -1 }).AsTask();
            await Task.Delay(300);
            server.Dispose();
            await Assert.ThrowsAsync<RemoteRequestException>(() => WithLimit(task));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task HandlerIsResolvedFromScopePerRequest(bool pipe)
        {
            var (name, port) = (NewPipeName(), GetFreePort());
            using var server = Build(pipe, name, port, true);
            await StartHostedServices(server);
            using var client = Build(pipe, name, port, false);
            var handler = client.GetRequiredService<IRemoteRequestHandler<ScopeTestRequest, int>>();

            var disposed = ScopeTestHandler.DisposedCount;
            var id1 = await WithLimit(handler.InvokeAsync(new ScopeTestRequest()).AsTask());
            var id2 = await WithLimit(handler.InvokeAsync(new ScopeTestRequest()).AsTask());
            id1.Should().NotBe(id2);
            await WaitUntil(() => ScopeTestHandler.DisposedCount >= disposed + 2);
            ScopeTestHandler.DisposedCount.Should().BeGreaterOrEqualTo(disposed + 2);
        }

        [Fact]
        public async Task NamedPipeServerAcceptsNextClient()
        {
            var name = NewPipeName();
            using var server = Build(true, name, 0, true);
            await StartHostedServices(server);

            for (int i = 0; i < 3; i++)
            {
                // disconnect in the middle of the message.
                using (var broken = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous))
                {
                    await broken.ConnectAsync(10000);
                    await broken.WriteAsync(new byte[] { 100, 0, 0, 0, 1 }, 0, 5);
                }

                using var client = Build(true, name, 0, false);
                var handler = client.GetRequiredService<IRemoteRequestHandler<ConnectionTestRequest, string>>();
                (await WithLimit(handler.InvokeAsync(new ConnectionTestRequest { Value = i }).AsTask())).Should().Be("ECHO:" + i);
            }
        }

        [Fact]
        public async Task TcpConnectAgainAfterFailed()
        {
            var port = GetFreePort();
            using var client = Build(false, null, port, false);
            var handler = client.GetRequiredService<IRemoteRequestHandler<ConnectionTestRequest, string>>();
            for (int i = 0; i < 2; i++)
            {
                await Assert.ThrowsAnyAsync<SocketException>(() => WithLimit(handler.InvokeAsync(new ConnectionTestRequest { Value = 1 }).AsTask()));
            }

            using var server = Build(false, null, port, true);
            await StartHostedServices(server);
            (await WithLimit(handler.InvokeAsync(new ConnectionTestRequest { Value = 1 }).AsTask())).Should().Be("ECHO:1");
        }

        // Unhandled exception of async void terminates the process.
        [Fact]
        public async Task DisposeWhileConnecting()
        {
            using (var client = Build(true, NewPipeName(), 0, false))
            {
                await client.GetRequiredService<IDistributedPublisher<int, int>>().PublishAsync(1, 1);
                await Task.Delay(100);
            }

            using (var server = Build(true, NewPipeName(), 0, true))
            {
                await StartHostedServices(server);
                await Task.Delay(100);
            }
            await Task.Delay(300);
        }

        [Theory]
        [InlineData(true, InstanceLifetime.Singleton)]
        [InlineData(false, InstanceLifetime.Singleton)]
        [InlineData(true, InstanceLifetime.Scoped)]
        [InlineData(false, InstanceLifetime.Scoped)]
        public async Task PubSubFromMultipleScopes(bool pipe, InstanceLifetime messagePipeLifetime)
        {
            using var provider = Build(pipe, NewPipeName(), GetFreePort(), null, x => x.InstanceLifetime = messagePipeLifetime);
            using var scope1 = provider.CreateScope();
            using var scope2 = provider.CreateScope();

            var result = new List<int>();
            await scope1.ServiceProvider.GetRequiredService<IDistributedSubscriber<int, int>>().SubscribeAsync(1, x => { lock (result) result.Add(x); });
            await scope2.ServiceProvider.GetRequiredService<IDistributedSubscriber<int, int>>().SubscribeAsync(1, x => { lock (result) result.Add(x * 10); });
            await scope2.ServiceProvider.GetRequiredService<IDistributedPublisher<int, int>>().PublishAsync(1, 5);

            await WaitUntil(() => { lock (result) return result.Count >= 2; });
            result.Should().BeEquivalentTo(new[] { 5, 50 });
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ScopedLifetime(bool pipe)
        {
            using var provider = Build(pipe, NewPipeName(), GetFreePort(), null, lifetime: InstanceLifetime.Scoped);
            using var scope = provider.CreateScope();

            var result = new List<int>();
            await scope.ServiceProvider.GetRequiredService<IDistributedSubscriber<int, int>>().SubscribeAsync(1, x => { lock (result) result.Add(x); });
            await scope.ServiceProvider.GetRequiredService<IDistributedPublisher<int, int>>().PublishAsync(1, 5);

            await WaitUntil(() => { lock (result) return result.Count >= 1; });
            result.Should().Equal(5);
        }
    }
}
