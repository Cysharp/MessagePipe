using MessagePack;
using MessagePipe.Interprocess.Internal;
#if !UNITY_2018_3_OR_NEWER
using Microsoft.Extensions.DependencyInjection;
using System.Threading.Channels;
#endif
using System;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MessagePipe.Interprocess.Workers
{
    [Preserve]
    public sealed class NamedPipeWorker : IDisposable
    {
        readonly string pipeName;
        readonly IServiceProvider provider;
        readonly CancellationTokenSource cancellationTokenSource;
        readonly IAsyncPublisher<IInterprocessKey, IInterprocessValue> publisher;
        readonly MessagePipeInterprocessNamedPipeOptions options;

        // Channel is used from publisher for thread safety of write packet
        int initializedServer = 0;
        Lazy<NamedPipeServerStream> server;
        Channel<byte[]> channel;

        int initializedClient = 0;
        volatile bool isClientClosed;
        Lazy<NamedPipeClientStream> client;

        // request-response
        int messageId = 0;
        ConcurrentDictionary<int, TaskCompletionSource<IInterprocessValue>> responseCompletions = new ConcurrentDictionary<int, TaskCompletionSource<IInterprocessValue>>();

        // create from DI
        [Preserve]
        public NamedPipeWorker(IServiceProvider provider, MessagePipeInterprocessNamedPipeOptions options, IAsyncPublisher<IInterprocessKey, IInterprocessValue> publisher)
        {
            this.pipeName = options.PipeName;
            this.provider = provider;
            this.cancellationTokenSource = new CancellationTokenSource();
            this.options = options;
            this.publisher = publisher;

            this.server = CreateLazyServerStream();

            this.client = new Lazy<NamedPipeClientStream>(() =>
            {
                return new NamedPipeClientStream(options.ServerName, options.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            });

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

        Lazy<NamedPipeServerStream> CreateLazyServerStream()
        {
            return new Lazy<NamedPipeServerStream>(() => new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous));
        }

        public void Publish<TKey, TMessage>(TKey key, TMessage message)
        {
            if (Interlocked.Increment(ref initializedClient) == 1) // first incr, channel not yet started
            {
                _ = client.Value; // init
                RunPublishLoop();
            }

            var buffer = MessageBuilder.BuildPubSubMessage(key, message, options.MessagePackSerializerOptions);
            channel.Writer.TryWrite(buffer);
        }

        public async ValueTask<TResponse> RequestAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Interlocked.Increment(ref initializedClient) == 1) // first incr, channel not yet started
            {
                _ = client.Value; // init
                RunPublishLoop();
            }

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

        public void StartReceiver()
        {
            if (Interlocked.Increment(ref initializedServer) == 1) // first incr, channel not yet started
            {
                RunServerLoop(server.Value);
            }
        }

        // Send packet to pipe from publisher
        async void RunPublishLoop()
        {
            var reader = channel.Reader;
            var token = cancellationTokenSource.Token;
            var pipeStream = client.Value;

            try
            {
#if !UNITY_2018_3_OR_NEWER
                await pipeStream.ConnectAsync(Timeout.Infinite, token).ConfigureAwait(false);
#else
                await System.Threading.Tasks.Task.Run(() => pipeStream.Connect(), token);
#endif
                RunClientReceiveLoop(pipeStream, token); // client connected, setup receive loop

                while (await reader.WaitToReadAsync(token).ConfigureAwait(false))
                {
                    while (reader.TryRead(out var item))
                    {
                        await pipeStream.WriteAsync(item, 0, item.Length, token).ConfigureAwait(false);
                    }
                }
            }
            catch (IOException)
            {
                CloseClient(); // connection closed.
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

        async void RunClientReceiveLoop(Stream pipeStream, CancellationToken token)
        {
            await ReceiveLoopAsync(pipeStream, token).ConfigureAwait(false);
            CloseClient();
        }

        async void RunServerLoop(NamedPipeServerStream pipeStream)
        {
            var token = cancellationTokenSource.Token;
            try
            {
                while (true)
                {
                    try
                    {
#if !UNITY_2018_3_OR_NEWER
                        await pipeStream.WaitForConnectionAsync(token).ConfigureAwait(false);
#else
                        await System.Threading.Tasks.Task.Run(() => pipeStream.WaitForConnection(), token);
#endif
                        await ReceiveLoopAsync(pipeStream, token).ConfigureAwait(false);
                    }
                    catch (IOException)
                    {
                        // client was disconnected before accept, wait next connection.
                    }

                    // disconnected, wait reconnect
                    if (token.IsCancellationRequested) return;
#if !UNITY_2018_3_OR_NEWER
                    try
                    {
                        // Reuse the pipe. On Unix, Dispose also closes the connections of the next clients that wait for accept.
                        pipeStream.Disconnect();
                        continue;
                    }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is IOException)
                    {
                        // not connected or broken, create new one.
                    }
#endif
                    pipeStream.Dispose();
                    if (token.IsCancellationRequested) return;
                    server = CreateLazyServerStream();
                    pipeStream = server.Value;
                }
            }
            catch (Exception ex)
            {
                if (ex is OperationCanceledException) return;
                if (token.IsCancellationRequested) return;
                options.UnhandledErrorHandler("network error, receive loop will terminate." + Environment.NewLine, ex);
            }
            finally
            {
                pipeStream.Dispose();
            }
        }

        // Receive from pipe and push value to subscribers.
        async ValueTask ReceiveLoopAsync(Stream pipeStream, CancellationToken token)
        {
            var reader = new MessageStreamReader();
            while (!token.IsCancellationRequested)
            {
                byte[] value;
                try
                {
                    while (!reader.TryRead(out value))
                    {
                        var readLen = await pipeStream.ReadAsync(reader.Buffer, reader.WriteOffset, reader.WriteLength, token).ConfigureAwait(false);
                        if (readLen == 0) return; // end of stream(disconnect)
                        reader.Advance(readLen);
                    }
                }
                catch (IOException)
                {
                    return; // connection closed.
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
                                    var request = MessagePackSerializer.Deserialize(genericArgs[0], message.ValueMemory.Span, options.MessagePackSerializerOptions);
                                    var responseTask = coreInterfaceType.GetMethod("InvokeAsync")!.Invoke(service, new[] { request, CancellationToken.None });
                                    var task = typeof(ValueTask<>).MakeGenericType(genericArgs[1]).GetMethod("AsTask")!.Invoke(responseTask, null);
                                    await ((System.Threading.Tasks.Task)task!); // Task<T> -> Task
                                    var result = task.GetType().GetProperty("Result")!.GetValue(task);
                                    resultBytes = MessageBuilder.BuildRemoteResponseMessage(mid, genericArgs[1], result!, options.MessagePackSerializerOptions);
                                }
                                catch (Exception ex)
                                {
                                    // NOTE: ok to send stacktrace?
                                    resultBytes = MessageBuilder.BuildRemoteResponseError(mid, ex.ToString(), options.MessagePackSerializerOptions);
                                }

                                await pipeStream.WriteAsync(resultBytes, 0, resultBytes.Length).ConfigureAwait(false);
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
                catch (IOException)
                {
                    return; // connection closed.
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
