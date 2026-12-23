using MessagePack;
using MessagePipe.Interprocess.Internal;
#if !UNITY_2018_3_OR_NEWER
using Microsoft.Extensions.DependencyInjection;
using System.Threading.Channels;
#endif
using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MessagePipe.Interprocess.Workers
{
    [Preserve]
    public sealed class TcpWorker : IDisposable
    {
        readonly IServiceProvider provider;
        readonly CancellationTokenSource cancellationTokenSource;
        readonly IAsyncPublisher<IInterprocessKey, IInterprocessValue> publisher;
        readonly MessagePipeInterprocessOptions options;

        // Channel is used from publisher for thread safety of write packet
        int initializedServer = 0;
        Lazy<SocketTcpServer> server;
        Channel<byte[]> channel;

        readonly object clientGate = new object();
        volatile bool initializedClient;
        volatile bool isClientClosed;
        Lazy<SocketTcpClient> client;

        // request-response
        int messageId = 0;
        ConcurrentDictionary<int, TaskCompletionSource<IInterprocessValue>> responseCompletions = new ConcurrentDictionary<int, TaskCompletionSource<IInterprocessValue>>();

        // create from DI
        [Preserve]
        public TcpWorker(IServiceProvider provider, MessagePipeInterprocessTcpOptions options, IAsyncPublisher<IInterprocessKey, IInterprocessValue> publisher)
        {
            this.provider = provider;
            this.cancellationTokenSource = new CancellationTokenSource();
            this.options = options;
            this.publisher = publisher;

            this.server = new Lazy<SocketTcpServer>(() =>
            {
                return SocketTcpServer.Listen(options.Host, options.Port);
            });

            this.client = new Lazy<SocketTcpClient>(() =>
            {
                return SocketTcpClient.Connect(options.Host, options.Port);
            }, LazyThreadSafetyMode.PublicationOnly); // does not cache the exception

#if !UNITY_2018_3_OR_NEWER
            this.channel = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions()
            {
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = true
            });
#else
            this.channel = Channel.CreateSingleConsumerUnbounded<byte[]>();
#endif

            if (options.HostAsServer != null && options.HostAsServer.Value)
            {
                StartReceiver();
            }
        }
#if NET5_0_OR_GREATER
        [Preserve]
        public TcpWorker(IServiceProvider provider, MessagePipeInterprocessTcpUdsOptions options, IAsyncPublisher<IInterprocessKey, IInterprocessValue> publisher)
        {
            this.provider = provider;
            this.cancellationTokenSource = new CancellationTokenSource();
            this.options = options;
            this.publisher = publisher;

            this.server = new Lazy<SocketTcpServer>(() =>
            {
                return SocketTcpServer.ListenUds(options.SocketPath);
            });

            this.client = new Lazy<SocketTcpClient>(() =>
            {
                return SocketTcpClient.ConnectUds(options.SocketPath);
            }, LazyThreadSafetyMode.PublicationOnly); // does not cache the exception

#if !UNITY_2018_3_OR_NEWER
            this.channel = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions()
            {
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = true
            });
#else
            this.channel = Channel.CreateSingleConsumerUnbounded<byte[]>();
#endif

            if (options.HostAsServer != null && options.HostAsServer.Value)
            {
                StartReceiver();
            }
        }
#endif
        void InitializeClient()
        {
            if (initializedClient) return;
            lock (clientGate)
            {
                if (initializedClient) return;
                _ = client.Value; // connect, if failed then next call tries again.
                initializedClient = true;
                RunPublishLoop();
            }
        }

        public void Publish<TKey, TMessage>(TKey key, TMessage message)
        {
            InitializeClient();

            var buffer = MessageBuilder.BuildPubSubMessage(key, message, options.MessagePackSerializerOptions);
            channel.Writer.TryWrite(buffer);
        }

        public async ValueTask<TResponse> RequestAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            InitializeClient();

            var mid = Interlocked.Increment(ref messageId);
            var tcs = new TaskCompletionSource<IInterprocessValue>();
            responseCompletions[mid] = tcs;
            var registration = default(CancellationTokenRegistration);
            try
            {
                if (isClientClosed) // check after added to responseCompletions, CloseClient sets the flag before clears it.
                {
                    throw CreateConnectionClosedException();
                }
                if (cancellationToken.CanBeCanceled)
                {
                    registration = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
                }

                var buffer = MessageBuilder.BuildRemoteRequestMessage(typeof(TRequest), typeof(TResponse), mid, request, options.MessagePackSerializerOptions);
                channel.Writer.TryWrite(buffer);
                var memoryValue = await tcs.Task.ConfigureAwait(false);
                return MessagePackSerializer.Deserialize<TResponse>(memoryValue.ValueMemory.Span, options.MessagePackSerializerOptions);
            }
            finally
            {
                registration.Dispose();
                responseCompletions.TryRemove(mid, out _);
            }
        }

        static RemoteRequestException CreateConnectionClosedException()
        {
            return new RemoteRequestException("Connection was closed, can not receive the response.");
        }

        // Response never comes after the connection was closed.
        void CloseClient()
        {
            isClientClosed = true;
            foreach (var item in responseCompletions)
            {
                if (responseCompletions.TryRemove(item.Key, out var tcs))
                {
                    tcs.TrySetException(CreateConnectionClosedException());
                }
            }
        }

        // Send packet to tcp socket from publisher
        async void RunPublishLoop()
        {
            var reader = channel.Reader;
            var token = cancellationTokenSource.Token;
            var tcpClient = client.Value;
            RunClientReceiveLoop(tcpClient); // also setup receive loop

            try
            {
                while (await reader.WaitToReadAsync(token).ConfigureAwait(false))
                {
                    while (reader.TryRead(out var item))
                    {
                        await tcpClient.SendAsync(item, token).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception ex)
            {
                if (ex is OperationCanceledException) return;
                if (token.IsCancellationRequested) return;

                // network error, terminate.
                options.UnhandledErrorHandler("network error, publish loop will terminate." + Environment.NewLine, ex);
                CloseClient();
            }
        }

        public void StartReceiver()
        {
            if (Interlocked.Increment(ref initializedServer) == 1) // first incr, channel not yet started
            {
                var s = server.Value; // init
                s.StartAcceptLoopAsync(RunServerReceiveLoop, cancellationTokenSource.Token);
            }
        }

        async void RunClientReceiveLoop(SocketTcpClient client)
        {
            await ReceiveLoopAsync(client, cancellationTokenSource.Token).ConfigureAwait(false);
            CloseClient();
        }

        async void RunServerReceiveLoop(SocketTcpClient client)
        {
            try
            {
                var token = cancellationTokenSource.Token;

                // Close the connection when worker is disposed or the peer is disconnected.
                using (token.Register(x => ((SocketTcpClient)x!).Dispose(), client))
                {
                    await ReceiveLoopAsync(client, token).ConfigureAwait(false);
                }
            }
            catch (ObjectDisposedException)
            {
                // accepted at the same time as Dispose.
            }
            finally
            {
                client.Dispose();
            }
        }

        // Receive from tcp socket and push value to subscribers.
        async ValueTask ReceiveLoopAsync(SocketTcpClient client, CancellationToken token)
        {
            var reader = new MessageStreamReader();
            while (!token.IsCancellationRequested)
            {
                byte[] value;
                try
                {
                    while (!reader.TryRead(out value))
                    {
                        var readLen = await client.ReceiveAsync(reader.Buffer, reader.WriteOffset, reader.WriteLength, token).ConfigureAwait(false);
                        if (readLen == 0) return; // end of stream(disconnect)
                        reader.Advance(readLen);
                    }
                }
                catch (Exception ex)
                {
                    if (ex is OperationCanceledException) return;
                    if (token.IsCancellationRequested) return;

                    // network error, terminate.
                    options.UnhandledErrorHandler("network error, receive loop will terminate." + Environment.NewLine, ex);
                    return;
                }

                try
                {
                    var message = MessageBuilder.ReadPubSubMessage(value);
                    switch (message.MessageType)
                    {
                        case MessageType.PubSub:
                            publisher.Publish(message, message, CancellationToken.None);
                            break;
                        case MessageType.RemoteRequest:
                            {
                                // NOTE: should use without reflection(Expression.Compile)
                                var header = RequestHeader.Read(message.KeyMemory, options.MessagePackSerializerOptions);
                                var (mid, reqTypeName, resTypeName) = (header.MessageId, header.RequestType, header.ResponseType);
                                byte[] resultBytes;
                                try
                                {
                                    var t = AsyncRequestHandlerRegistory.Get(reqTypeName, resTypeName);
                                    var interfaceType = t.GetInterfaces().Where(x => x.IsGenericType && x.Name.StartsWith("IAsyncRequestHandler"))
                                        .First(x => x.GetGenericArguments().Any(y => y.FullName == header.RequestType));
                                    var coreInterfaceType = t.GetInterfaces().Where(x => x.IsGenericType && x.Name.StartsWith("IAsyncRequestHandlerCore"))
                                        .First(x => x.GetGenericArguments().Any(y => y.FullName == header.RequestType));
#if !UNITY_2018_3_OR_NEWER
                                    await using var scope = provider.CreateAsyncScope(); // scope per request, handler is Scoped in default.
                                    var service = scope.ServiceProvider.GetRequiredService(interfaceType); // IAsyncRequestHandler<TRequest,TResponse>
#else
                                    var service = provider.GetRequiredService(interfaceType); // IAsyncRequestHandler<TRequest,TResponse>
#endif
                                    var genericArgs = interfaceType.GetGenericArguments(); // [TRequest, TResponse]
                                    // Unity IL2CPP does not work(can not invoke nongenerics MessagePackSerializer)
                                    var request = MessagePackSerializer.Deserialize(genericArgs[0], message.ValueMemory.Span, options.MessagePackSerializerOptions);
                                    var responseTask = coreInterfaceType.GetMethod("InvokeAsync")!.Invoke(service, new[] { request, CancellationToken.None });
#if !UNITY_2018_3_OR_NEWER
                                    var task = typeof(ValueTask<>).MakeGenericType(genericArgs[1]).GetMethod("AsTask")!.Invoke(responseTask, null);
#else
                                    var asTask = typeof(UniTaskExtensions).GetMethods().First(x => x.IsGenericMethod && x.Name == "AsTask")
                                        .MakeGenericMethod(genericArgs[1]);
                                    var task = asTask.Invoke(null, new[] { responseTask });
#endif
                                    await ((System.Threading.Tasks.Task)task!); // Task<T> -> Task
                                    var result = task.GetType().GetProperty("Result")!.GetValue(task);
                                    resultBytes = MessageBuilder.BuildRemoteResponseMessage(mid, genericArgs[1], result!, options.MessagePackSerializerOptions);
                                }
                                catch (Exception ex)
                                {
                                    // NOTE: ok to send stacktrace?
                                    resultBytes = MessageBuilder.BuildRemoteResponseError(mid, ex.ToString(), options.MessagePackSerializerOptions);
                                }

                                await client.SendAsync(resultBytes).ConfigureAwait(false);
                            }
                            break;
                        case MessageType.RemoteResponse:
                        case MessageType.RemoteError:
                            {
                                var mid = MessageBuilder.ReadMessageId(message.KeyMemory);
                                if (responseCompletions.TryRemove(mid, out var tcs))
                                {
                                    if (message.MessageType == MessageType.RemoteResponse)
                                    {
                                        tcs.TrySetResult(message); // synchronous completion, use memory buffer immediately.
                                    }
                                    else
                                    {
                                        var errorMsg = MessagePackSerializer.Deserialize<string>(message.ValueMemory.Span, options.MessagePackSerializerOptions);
                                        tcs.TrySetException(new RemoteRequestException(errorMsg));
                                    }
                                }
                            }
                            break;
                        default:
                            break;
                    }
                }
                catch (Exception ex)
                {
                    if (ex is OperationCanceledException) continue;
                    options.UnhandledErrorHandler("", ex);
                }
            }
        }

        public void Dispose()
        {
            channel.Writer.TryComplete();

            cancellationTokenSource.Cancel();
            cancellationTokenSource.Dispose();

            if (server.IsValueCreated)
            {
                server.Value.Dispose();
            }

            if (client.IsValueCreated)
            {
                client.Value.Dispose();
            }

            isClientClosed = true;
            foreach (var item in responseCompletions)
            {
                item.Value.TrySetCanceled();
            }
        }
    }
}
