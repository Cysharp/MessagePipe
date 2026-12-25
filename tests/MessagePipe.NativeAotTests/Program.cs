using MessagePipe;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

// Smoke test for NativeAOT. Returns non-zero exit code if any test is failed.

var runner = new TestRunner();

Console.WriteLine($"IsDynamicCodeSupported: {RuntimeFeature.IsDynamicCodeSupported}");

// default provider, registers explicitly.
MessagePipeOptions capturedOptions = default!;
var services = new ServiceCollection();
services.AddMessagePipe(options => capturedOptions = options)
    .AddMessageBroker<int>()
    .AddMessageBroker<StructMessage>()
    .AddMessageBroker<int, ClassMessage>()
    .AddMessageBroker<StructKey, StructMessage>()
    .AddInMemoryDistributedMessageBroker<int, StructMessage>()
    .AddRequestHandler<PingHandler>()
    .AddAsyncRequestHandler<AsyncPingHandler>()
    .AddRequestHandler<int, long, IntHandler>()
    .AddRequestHandler<int, long, IntHandler2>()
    .AddAsyncRequestHandler<int, long, AsyncIntHandler>()
    .AddMessageHandlerFilter<DoubleFilter>();
var provider = services.BuildServiceProvider();

runner.Run("auto registration is disabled by default if dynamic code is not supported", () =>
{
    AreEqual(false, RuntimeFeature.IsDynamicCodeSupported);
    AreEqual(false, capturedOptions.EnableAutoRegistration);
    AreEqual(false, new MessagePipeOptions().EnableAutoRegistration);
});

// reference types are resolved by open generics

runner.Run("class message", () =>
{
    var pub = provider.GetRequiredService<IPublisher<ClassMessage>>();
    var sub = provider.GetRequiredService<ISubscriber<ClassMessage>>();
    var received = 0;
    using var d = sub.Subscribe(x => received += x.Value);
    pub.Publish(new ClassMessage { Value = 10 });
    AreEqual(10, received);
});

runner.Run("string message", () =>
{
    var pub = provider.GetRequiredService<IPublisher<string>>();
    var sub = provider.GetRequiredService<ISubscriber<string>>();
    string? received = null;
    using var d = sub.Subscribe(x => received = x);
    pub.Publish("hello");
    AreEqual("hello", received);
});

runner.Run("class message(async)", () =>
{
    var pub = provider.GetRequiredService<IAsyncPublisher<ClassMessage>>();
    var sub = provider.GetRequiredService<IAsyncSubscriber<ClassMessage>>();
    var received = 0;
    using var d = sub.Subscribe((x, ct) => { received += x.Value; return default; });
    pub.PublishAsync(new ClassMessage { Value = 10 }).AsTask().GetAwaiter().GetResult();
    AreEqual(10, received);
});

runner.Run("class message(buffered)", () =>
{
    var pub = provider.GetRequiredService<IBufferedPublisher<ClassMessage>>();
    var sub = provider.GetRequiredService<IBufferedSubscriber<ClassMessage>>();
    var received = 0;
    pub.Publish(new ClassMessage { Value = 10 });
    using var d = sub.Subscribe(x => received += x.Value);
    AreEqual(10, received);
});

runner.Run("class message(buffered async)", () =>
{
    var pub = provider.GetRequiredService<IBufferedAsyncPublisher<ClassMessage>>();
    var sub = provider.GetRequiredService<IBufferedAsyncSubscriber<ClassMessage>>();
    var received = 0;
    pub.PublishAsync(new ClassMessage { Value = 10 }).AsTask().GetAwaiter().GetResult();
    using var d = sub.SubscribeAsync((x, ct) => { received += x.Value; return default; }).AsTask().GetAwaiter().GetResult();
    AreEqual(10, received);
});

runner.Run("class message(singleton, scoped)", () =>
{
    using var scope = provider.CreateScope();
    var received = 0;
    using var d1 = scope.ServiceProvider.GetRequiredService<ISingletonSubscriber<ClassMessage>>().Subscribe(x => received += x.Value);
    using var d2 = scope.ServiceProvider.GetRequiredService<IScopedSubscriber<ClassMessage>>().Subscribe(x => received += x.Value);
    scope.ServiceProvider.GetRequiredService<ISingletonPublisher<ClassMessage>>().Publish(new ClassMessage { Value = 10 });
    scope.ServiceProvider.GetRequiredService<IScopedPublisher<ClassMessage>>().Publish(new ClassMessage { Value = 100 });
    AreEqual(110, received);
});

runner.Run("string key, class message", () =>
{
    var pub = provider.GetRequiredService<IPublisher<string, ClassMessage>>();
    var sub = provider.GetRequiredService<ISubscriber<string, ClassMessage>>();
    var received = 0;
    using var d = sub.Subscribe("foo", x => received += x.Value);
    pub.Publish("foo", new ClassMessage { Value = 10 });
    pub.Publish("bar", new ClassMessage { Value = 100 });
    AreEqual(10, received);
});

runner.Run("string key, class message(async)", () =>
{
    var pub = provider.GetRequiredService<IAsyncPublisher<string, ClassMessage>>();
    var sub = provider.GetRequiredService<IAsyncSubscriber<string, ClassMessage>>();
    var received = 0;
    using var d = sub.Subscribe("foo", (x, ct) => { received += x.Value; return default; });
    pub.PublishAsync("foo", new ClassMessage { Value = 10 }).AsTask().GetAwaiter().GetResult();
    AreEqual(10, received);
});

// value types require AddMessageBroker

runner.Run("int message", () =>
{
    var pub = provider.GetRequiredService<IPublisher<int>>();
    var sub = provider.GetRequiredService<ISubscriber<int>>();
    var received = 0;
    using var d = sub.Subscribe(x => received += x);
    pub.Publish(10);
    AreEqual(10, received);
});

runner.Run("struct message", () =>
{
    var pub = provider.GetRequiredService<IPublisher<StructMessage>>();
    var sub = provider.GetRequiredService<ISubscriber<StructMessage>>();
    var received = 0;
    using var d = sub.Subscribe(x => received += x.Value);
    pub.Publish(new StructMessage { Value = 10 });
    AreEqual(10, received);
});

runner.Run("struct message(async)", () =>
{
    var pub = provider.GetRequiredService<IAsyncPublisher<StructMessage>>();
    var sub = provider.GetRequiredService<IAsyncSubscriber<StructMessage>>();
    var received = 0;
    using var d = sub.Subscribe((x, ct) => { received += x.Value; return default; });
    pub.PublishAsync(new StructMessage { Value = 10 }).AsTask().GetAwaiter().GetResult();
    pub.PublishAsync(new StructMessage { Value = 100 }, AsyncPublishStrategy.Sequential).AsTask().GetAwaiter().GetResult();
    AreEqual(110, received);
});

runner.Run("struct message(buffered, buffered async)", () =>
{
    var received = 0;
    provider.GetRequiredService<IBufferedPublisher<StructMessage>>().Publish(new StructMessage { Value = 10 });
    using var d1 = provider.GetRequiredService<IBufferedSubscriber<StructMessage>>().Subscribe(x => received += x.Value);
    provider.GetRequiredService<IBufferedAsyncPublisher<StructMessage>>().PublishAsync(new StructMessage { Value = 100 }).AsTask().GetAwaiter().GetResult();
    using var d2 = provider.GetRequiredService<IBufferedAsyncSubscriber<StructMessage>>().SubscribeAsync((x, ct) => { received += x.Value; return default; }).AsTask().GetAwaiter().GetResult();
    AreEqual(110, received);
});

runner.Run("struct message(singleton, scoped)", () =>
{
    using var scope = provider.CreateScope();
    var received = 0;
    using var d1 = scope.ServiceProvider.GetRequiredService<ISingletonSubscriber<StructMessage>>().Subscribe(x => received += x.Value);
    using var d2 = scope.ServiceProvider.GetRequiredService<IScopedSubscriber<StructMessage>>().Subscribe(x => received += x.Value);
    using var d3 = scope.ServiceProvider.GetRequiredService<ISingletonAsyncSubscriber<StructMessage>>().Subscribe((x, ct) => { received += x.Value; return default; });
    using var d4 = scope.ServiceProvider.GetRequiredService<IScopedAsyncSubscriber<StructMessage>>().Subscribe((x, ct) => { received += x.Value; return default; });
    scope.ServiceProvider.GetRequiredService<ISingletonPublisher<StructMessage>>().Publish(new StructMessage { Value = 1 });
    scope.ServiceProvider.GetRequiredService<IScopedPublisher<StructMessage>>().Publish(new StructMessage { Value = 10 });
    scope.ServiceProvider.GetRequiredService<ISingletonAsyncPublisher<StructMessage>>().PublishAsync(new StructMessage { Value = 100 }).AsTask().GetAwaiter().GetResult();
    scope.ServiceProvider.GetRequiredService<IScopedAsyncPublisher<StructMessage>>().PublishAsync(new StructMessage { Value = 1000 }).AsTask().GetAwaiter().GetResult();
    AreEqual(1111, received);
});

runner.Run("int key, class message", () =>
{
    var pub = provider.GetRequiredService<IPublisher<int, ClassMessage>>();
    var sub = provider.GetRequiredService<ISubscriber<int, ClassMessage>>();
    var received = 0;
    using var d = sub.Subscribe(1, x => received += x.Value);
    pub.Publish(1, new ClassMessage { Value = 10 });
    pub.Publish(2, new ClassMessage { Value = 100 });
    AreEqual(10, received);
});

runner.Run("struct key, struct message(sync, async, singleton, scoped)", () =>
{
    using var scope = provider.CreateScope();
    var p = scope.ServiceProvider;
    var key = new StructKey { Id = 1 };
    var received = 0;
    using var d1 = p.GetRequiredService<ISubscriber<StructKey, StructMessage>>().Subscribe(key, x => received += x.Value);
    using var d2 = p.GetRequiredService<IAsyncSubscriber<StructKey, StructMessage>>().Subscribe(key, (x, ct) => { received += x.Value; return default; });
    using var d3 = p.GetRequiredService<ISingletonSubscriber<StructKey, StructMessage>>().Subscribe(key, x => received += x.Value);
    using var d4 = p.GetRequiredService<IScopedSubscriber<StructKey, StructMessage>>().Subscribe(key, x => received += x.Value);
    using var d5 = p.GetRequiredService<ISingletonAsyncSubscriber<StructKey, StructMessage>>().Subscribe(key, (x, ct) => { received += x.Value; return default; });
    using var d6 = p.GetRequiredService<IScopedAsyncSubscriber<StructKey, StructMessage>>().Subscribe(key, (x, ct) => { received += x.Value; return default; });
    p.GetRequiredService<IPublisher<StructKey, StructMessage>>().Publish(key, new StructMessage { Value = 1 });
    p.GetRequiredService<IAsyncPublisher<StructKey, StructMessage>>().PublishAsync(key, new StructMessage { Value = 10 }).AsTask().GetAwaiter().GetResult();
    p.GetRequiredService<ISingletonPublisher<StructKey, StructMessage>>().Publish(key, new StructMessage { Value = 100 });
    p.GetRequiredService<IScopedPublisher<StructKey, StructMessage>>().Publish(key, new StructMessage { Value = 1000 });
    p.GetRequiredService<ISingletonAsyncPublisher<StructKey, StructMessage>>().PublishAsync(key, new StructMessage { Value = 10000 }).AsTask().GetAwaiter().GetResult();
    p.GetRequiredService<IScopedAsyncPublisher<StructKey, StructMessage>>().PublishAsync(key, new StructMessage { Value = 100000 }).AsTask().GetAwaiter().GetResult();
    p.GetRequiredService<IPublisher<StructKey, StructMessage>>().Publish(new StructKey { Id = 2 }, new StructMessage { Value = 5 });
    AreEqual(111111, received);
});

runner.Run("in-memory distributed, int key, struct message", () =>
{
    var pub = provider.GetRequiredService<IDistributedPublisher<int, StructMessage>>();
    var sub = provider.GetRequiredService<IDistributedSubscriber<int, StructMessage>>();
    var received = 0;
    var d = sub.SubscribeAsync(1, x => received += x.Value).AsTask().GetAwaiter().GetResult();
    pub.PublishAsync(1, new StructMessage { Value = 10 }).AsTask().GetAwaiter().GetResult();
    pub.PublishAsync(2, new StructMessage { Value = 100 }).AsTask().GetAwaiter().GetResult();
    d.DisposeAsync().AsTask().GetAwaiter().GetResult();
    AreEqual(10, received);
});

// EventFactory, GlobalMessagePipe

runner.Run("EventFactory", () =>
{
    var factory = provider.GetRequiredService<EventFactory>();
    var received = 0;
    var (pub1, sub1) = factory.CreateEvent<ClassMessage>();
    var (pub2, sub2) = factory.CreateEvent<StructMessage>();
    using var d1 = sub1.Subscribe(x => received += x.Value);
    using var d2 = sub2.Subscribe(x => received += x.Value);
    pub1.Publish(new ClassMessage { Value = 10 });
    pub2.Publish(new StructMessage { Value = 100 });
    AreEqual(110, received);
});

runner.Run("GlobalMessagePipe", () =>
{
    GlobalMessagePipe.SetProvider(provider);
    var received = 0;
    using var d1 = GlobalMessagePipe.GetSubscriber<ClassMessage>().Subscribe(x => received += x.Value);
    using var d2 = GlobalMessagePipe.GetSubscriber<int, ClassMessage>().Subscribe(1, x => received += x.Value);
    using var d3 = GlobalMessagePipe.GetAsyncSubscriber<StructMessage>().Subscribe((x, ct) => { received += x.Value; return default; });
    GlobalMessagePipe.GetPublisher<ClassMessage>().Publish(new ClassMessage { Value = 1 });
    GlobalMessagePipe.GetPublisher<int, ClassMessage>().Publish(1, new ClassMessage { Value = 10 });
    GlobalMessagePipe.GetAsyncPublisher<StructMessage>().PublishAsync(new StructMessage { Value = 100 }).AsTask().GetAwaiter().GetResult();
    AreEqual(111, received);
});

// filters

runner.Run("filter instance", () =>
{
    var pub = provider.GetRequiredService<IPublisher<ClassMessage>>();
    var sub = provider.GetRequiredService<ISubscriber<ClassMessage>>();
    var received = 0;
    using var d = sub.Subscribe(x => received += x.Value, new DoubleFilter());
    pub.Publish(new ClassMessage { Value = 10 });
    AreEqual(20, received);
});

runner.Run("filter attribute", () =>
{
    var pub = provider.GetRequiredService<IPublisher<ClassMessage>>();
    var sub = provider.GetRequiredService<ISubscriber<ClassMessage>>();
    var handler = new FilteredHandler();
    using var d = sub.Subscribe(handler);
    pub.Publish(new ClassMessage { Value = 10 });
    AreEqual(20, handler.Received);
});

runner.Run("predicate filter", () =>
{
    var pub = provider.GetRequiredService<IPublisher<StructMessage>>();
    var sub = provider.GetRequiredService<ISubscriber<StructMessage>>();
    var received = 0;
    using var d = sub.Subscribe(x => received += x.Value, x => x.Value >= 10);
    pub.Publish(new StructMessage { Value = 1 });
    pub.Publish(new StructMessage { Value = 10 });
    AreEqual(10, received);
});

runner.Run("global filter(closed generics)", () =>
{
    var p = new ServiceCollection()
        .AddMessagePipe(options =>
        {
            options.AddGlobalMessageHandlerFilter<DoubleFilter>();
            options.AddGlobalMessageHandlerFilter<CountFilter<StructMessage>>();
            options.AddGlobalAsyncMessageHandlerFilter<AsyncCountFilter<StructMessage>>();
            options.AddGlobalRequestHandlerFilter<IncrementResponseFilter>();
            options.AddGlobalAsyncRequestHandlerFilter<AsyncIncrementResponseFilter>();
        })
        .AddMessageBroker<StructMessage>()
        .AddRequestHandler<int, long, IntHandler>()
        .AddAsyncRequestHandler<int, long, AsyncIntHandler>()
        .Services
        .BuildServiceProvider();

    var received = 0;
    using var d1 = p.GetRequiredService<ISubscriber<ClassMessage>>().Subscribe(x => received += x.Value);
    p.GetRequiredService<IPublisher<ClassMessage>>().Publish(new ClassMessage { Value = 10 });
    AreEqual(20, received);

    CountFilter<StructMessage>.Count = 0;
    AsyncCountFilter<StructMessage>.Count = 0;
    using var d2 = p.GetRequiredService<ISubscriber<StructMessage>>().Subscribe(x => received += x.Value);
    using var d3 = p.GetRequiredService<IAsyncSubscriber<StructMessage>>().Subscribe((x, ct) => { received += x.Value; return default; });
    p.GetRequiredService<IPublisher<StructMessage>>().Publish(new StructMessage { Value = 100 });
    p.GetRequiredService<IAsyncPublisher<StructMessage>>().PublishAsync(new StructMessage { Value = 1000 }).AsTask().GetAwaiter().GetResult();
    AreEqual(1120, received);
    AreEqual(1, CountFilter<StructMessage>.Count);
    AreEqual(1, AsyncCountFilter<StructMessage>.Count);

    using var scope = p.CreateScope();
    AreEqual(11L, scope.ServiceProvider.GetRequiredService<IRequestHandler<int, long>>().Invoke(10));
    AreEqual(13L, scope.ServiceProvider.GetRequiredService<IAsyncRequestHandler<int, long>>().InvokeAsync(10).AsTask().GetAwaiter().GetResult());
});

runner.Run("global filter(open generics, reference type message)", () =>
{
    var p = new ServiceCollection()
        .AddMessagePipe(AddOpenGenericFilter)
        .Services
        .BuildServiceProvider();

    CountFilter<ClassMessage>.Count = 0;
    CountFilter<string>.Count = 0;
    var received = 0;
    using var d1 = p.GetRequiredService<ISubscriber<ClassMessage>>().Subscribe(x => received += x.Value);
    using var d2 = p.GetRequiredService<ISubscriber<string>>().Subscribe(x => received += x.Length);
    p.GetRequiredService<IPublisher<ClassMessage>>().Publish(new ClassMessage { Value = 10 });
    p.GetRequiredService<IPublisher<string>>().Publish("foo");
    AreEqual(13, received);
    AreEqual(1, CountFilter<ClassMessage>.Count);
    AreEqual(1, CountFilter<string>.Count);
});

runner.Run("global filter(open generics, value type message with closed filter registration)", () =>
{
    var p = new ServiceCollection()
        .AddMessagePipe(AddOpenGenericFilter)
        .AddMessageBroker<StructMessage>()
        .AddMessageHandlerFilter<CountFilter<StructMessage>>()
        .Services
        .BuildServiceProvider();

    CountFilter<StructMessage>.Count = 0;
    var received = 0;
    using var d = p.GetRequiredService<ISubscriber<StructMessage>>().Subscribe(x => received += x.Value);
    p.GetRequiredService<IPublisher<StructMessage>>().Publish(new StructMessage { Value = 10 });
    AreEqual(10, received);
    AreEqual(1, CountFilter<StructMessage>.Count);
});

// request handlers

runner.Run("request handler", () =>
{
    using var scope = provider.CreateScope();
    var handler = scope.ServiceProvider.GetRequiredService<IRequestHandler<PingRequest, PongResponse>>();
    AreEqual(11, handler.Invoke(new PingRequest { Value = 10 }).Value);

    var all = scope.ServiceProvider.GetRequiredService<IRequestAllHandler<PingRequest, PongResponse>>();
    AreEqual(1, all.InvokeAll(new PingRequest { Value = 10 }).Length);
});

runner.Run("async request handler", () =>
{
    using var scope = provider.CreateScope();
    var handler = scope.ServiceProvider.GetRequiredService<IAsyncRequestHandler<PingRequest, PongResponse>>();
    AreEqual(12, handler.InvokeAsync(new PingRequest { Value = 10 }).AsTask().GetAwaiter().GetResult().Value);

    var all = scope.ServiceProvider.GetRequiredService<IAsyncRequestAllHandler<PingRequest, PongResponse>>();
    AreEqual(1, all.InvokeAllAsync(new PingRequest { Value = 10 }).AsTask().GetAwaiter().GetResult().Length);
    AreEqual(1, all.InvokeAllAsync(new PingRequest { Value = 10 }, AsyncPublishStrategy.Sequential).AsTask().GetAwaiter().GetResult().Length);

    AreEqual(typeof(AsyncPingHandler), AsyncRequestHandlerRegistory.Get(typeof(PingRequest).FullName!, typeof(PongResponse).FullName!));
});

runner.Run("request handler(value type)", () =>
{
    using var scope = provider.CreateScope();
    var handler = scope.ServiceProvider.GetRequiredService<IRequestHandler<int, long>>();
    AreEqual(11L, handler.Invoke(10)); // the last one is used

    var all = scope.ServiceProvider.GetRequiredService<IRequestAllHandler<int, long>>();
    var results = all.InvokeAll(10);
    AreEqual(2, results.Length);
    AreEqual(10L, results[0]);
    AreEqual(11L, results[1]);
});

runner.Run("async request handler(value type)", () =>
{
    using var scope = provider.CreateScope();
    var handler = scope.ServiceProvider.GetRequiredService<IAsyncRequestHandler<int, long>>();
    AreEqual(12L, handler.InvokeAsync(10).AsTask().GetAwaiter().GetResult());

    var all = scope.ServiceProvider.GetRequiredService<IAsyncRequestAllHandler<int, long>>();
    var results = all.InvokeAllAsync(10).AsTask().GetAwaiter().GetResult();
    AreEqual(1, results.Length);
    AreEqual(12L, results[0]);

    AreEqual(typeof(AsyncIntHandler), AsyncRequestHandlerRegistory.Get(typeof(int).FullName!, typeof(long).FullName!));
});

return runner.Report();

[UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Uses reference type messages, or value type message with closed filter registration.")]
static void AddOpenGenericFilter(MessagePipeOptions options)
{
    options.AddGlobalMessageHandlerFilter(typeof(CountFilter<>));
}

static void AreEqual<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException($"expected: {expected}, actual: {actual}");
    }
}

public sealed class TestRunner
{
    int succeeded;
    int failed;

    public void Run(string name, Action test)
    {
        try
        {
            test();
            succeeded++;
            Console.WriteLine($"[OK] {name}");
        }
        catch (Exception ex)
        {
            failed++;
            Console.WriteLine($"[NG] {name}");
            Console.WriteLine($"     {ex.GetType().Name}: {ex.Message}");
        }
    }

    public int Report()
    {
        Console.WriteLine();
        Console.WriteLine($"succeeded: {succeeded}, failed: {failed}");
        return (failed == 0) ? 0 : 1;
    }
}

public class ClassMessage
{
    public int Value { get; set; }
}

public struct StructMessage
{
    public int Value { get; set; }
}

public struct StructKey : IEquatable<StructKey>
{
    public int Id { get; set; }

    public bool Equals(StructKey other) => Id == other.Id;
    public override bool Equals(object? obj) => obj is StructKey other && Equals(other);
    public override int GetHashCode() => Id;
}

public class PingRequest
{
    public int Value { get; set; }
}

public class PongResponse
{
    public int Value { get; set; }
}

public class PingHandler : IRequestHandler<PingRequest, PongResponse>
{
    public PongResponse Invoke(PingRequest request) => new PongResponse { Value = request.Value + 1 };
}

public class AsyncPingHandler : IAsyncRequestHandler<PingRequest, PongResponse>
{
    public ValueTask<PongResponse> InvokeAsync(PingRequest request, CancellationToken cancellationToken = default)
    {
        return new ValueTask<PongResponse>(new PongResponse { Value = request.Value + 2 });
    }
}

public class IntHandler : IRequestHandler<int, long>
{
    public long Invoke(int request) => request;
}

public class IntHandler2 : IRequestHandler<int, long>
{
    public long Invoke(int request) => request + 1;
}

public class AsyncIntHandler : IAsyncRequestHandler<int, long>
{
    public ValueTask<long> InvokeAsync(int request, CancellationToken cancellationToken = default)
    {
        return new ValueTask<long>(request + 2);
    }
}

public class DoubleFilter : MessageHandlerFilter<ClassMessage>
{
    public override void Handle(ClassMessage message, Action<ClassMessage> next)
    {
        next(new ClassMessage { Value = message.Value * 2 });
    }
}

public class CountFilter<T> : MessageHandlerFilter<T>
{
    public static int Count;

    public override void Handle(T message, Action<T> next)
    {
        Count++;
        next(message);
    }
}

public class AsyncCountFilter<T> : AsyncMessageHandlerFilter<T>
{
    public static int Count;

    public override ValueTask HandleAsync(T message, CancellationToken cancellationToken, Func<T, CancellationToken, ValueTask> next)
    {
        Count++;
        return next(message, cancellationToken);
    }
}

public class IncrementResponseFilter : RequestHandlerFilter<int, long>
{
    public override long Invoke(int request, Func<int, long> next)
    {
        return next(request) + 1;
    }
}

public class AsyncIncrementResponseFilter : AsyncRequestHandlerFilter<int, long>
{
    public override async ValueTask<long> InvokeAsync(int request, CancellationToken cancellationToken, Func<int, CancellationToken, ValueTask<long>> next)
    {
        return (await next(request, cancellationToken)) + 1;
    }
}

[MessageHandlerFilter(typeof(DoubleFilter))]
public class FilteredHandler : IMessageHandler<ClassMessage>
{
    public int Received;

    public void Handle(ClassMessage message)
    {
        Received += message.Value;
    }
}
