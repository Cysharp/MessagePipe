using MessagePipe;
using MessagePipe.Tests;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

// for check diagnostics, modify namespace.
namespace __MessagePipe.Tests
{
    // explicit(closed generics) registration, it is required for value types in NativeAOT.
    public class ExplicitRegistrationTest
    {
        [Fact]
        public void AutoRegistrationIsEnabledByDefaultIfDynamicCodeIsSupported()
        {
            // the default is false only in NativeAOT, it is checked in MessagePipe.NativeAotTests.
            Assert.True(System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported);
            Assert.True(new MessagePipeOptions().EnableAutoRegistration);

            MessagePipeOptions captured = default!;
            new ServiceCollection().AddMessagePipe(x => captured = x);
            Assert.True(captured.EnableAutoRegistration);
        }

        [Fact]
        public async Task AddMessageBrokerKeyless()
        {
            var sc = new ServiceCollection();
            sc.AddMessagePipe().AddMessageBroker<int>();

            // registered as closed generics
            Assert.Contains(sc, x => x.ServiceType == typeof(IPublisher<int>) && x.ImplementationType == typeof(MessageBroker<int>));
            Assert.Contains(sc, x => x.ServiceType == typeof(IBufferedAsyncSubscriber<int>));
            Assert.Contains(sc, x => x.ServiceType == typeof(IScopedAsyncPublisher<int>) && x.Lifetime == ServiceLifetime.Scoped);

            var provider = sc.BuildServiceProvider();

            var received = 0;
            using var d1 = provider.GetRequiredService<ISubscriber<int>>().Subscribe(x => received += x);
            using var d2 = provider.GetRequiredService<IAsyncSubscriber<int>>().Subscribe((x, ct) => { received += x; return default; });
            using var d3 = provider.GetRequiredService<ISingletonSubscriber<int>>().Subscribe(x => received += x);

            provider.GetRequiredService<IPublisher<int>>().Publish(1);
            await provider.GetRequiredService<IAsyncPublisher<int>>().PublishAsync(10);
            provider.GetRequiredService<ISingletonPublisher<int>>().Publish(100);

            Assert.Equal(111, received);
        }

        [Fact]
        public async Task AddMessageBrokerBuffered()
        {
            var provider = TestHelper.BuildServiceProvider2(x => x.AddMessageBroker<int>());

            var received = 0;
            provider.GetRequiredService<IBufferedPublisher<int>>().Publish(1);
            using var d1 = provider.GetRequiredService<IBufferedSubscriber<int>>().Subscribe(x => received += x);
            Assert.Equal(1, received);

            await provider.GetRequiredService<IBufferedAsyncPublisher<int>>().PublishAsync(10);
            using var d2 = await provider.GetRequiredService<IBufferedAsyncSubscriber<int>>().SubscribeAsync((x, ct) => { received += x; return default; });
            Assert.Equal(11, received);
        }

        [Fact]
        public async Task AddMessageBrokerKeyed()
        {
            var sc = new ServiceCollection();
            sc.AddMessagePipe().AddMessageBroker<int, string>();

            Assert.Contains(sc, x => x.ServiceType == typeof(IPublisher<int, string>) && x.ImplementationType == typeof(MessageBroker<int, string>));
            Assert.Contains(sc, x => x.ServiceType == typeof(ISingletonAsyncSubscriber<int, string>) && x.Lifetime == ServiceLifetime.Singleton);

            var provider = sc.BuildServiceProvider();

            var received = "";
            using var d1 = provider.GetRequiredService<ISubscriber<int, string>>().Subscribe(1, x => received += x);
            using var d2 = provider.GetRequiredService<IAsyncSubscriber<int, string>>().Subscribe(1, (x, ct) => { received += x; return default; });

            provider.GetRequiredService<IPublisher<int, string>>().Publish(1, "a");
            provider.GetRequiredService<IPublisher<int, string>>().Publish(2, "x");
            await provider.GetRequiredService<IAsyncPublisher<int, string>>().PublishAsync(1, "b");

            Assert.Equal("ab", received);
        }

        [Fact]
        public void AddMessageBrokerUsesInstanceLifetimeAndDoesNotDuplicate()
        {
            var sc = new ServiceCollection();
            sc.AddMessagePipe(x => x.InstanceLifetime = InstanceLifetime.Scoped)
                .AddMessageBroker<int>()
                .AddMessageBroker<int>();

            var descriptor = Assert.Single(sc, x => x.ServiceType == typeof(IPublisher<int>));
            Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        }

        [Fact]
        public void AddMessageBrokerRequiresAddMessagePipe()
        {
            var builder = new MessagePipeBuilder(new ServiceCollection());
            Assert.Throws<ArgumentException>(() => builder.AddMessageBroker<int>());
        }

        [Fact]
        public async Task AddInMemoryDistributedMessageBrokerClosed()
        {
            var provider = TestHelper.BuildServiceProvider2(x => x.AddInMemoryDistributedMessageBroker<int, int>());

            var received = 0;
            await using var d = await provider.GetRequiredService<IDistributedSubscriber<int, int>>().SubscribeAsync(1, x => received += x);
            await provider.GetRequiredService<IDistributedPublisher<int, int>>().PublishAsync(1, 10);
            await provider.GetRequiredService<IDistributedPublisher<int, int>>().PublishAsync(2, 100);

            Assert.Equal(10, received);
        }

        [Fact]
        public void AddRequestHandlerClosed()
        {
            var sc = new ServiceCollection();
            sc.AddMessagePipe(x => x.EnableAutoRegistration = false)
                .AddRequestHandler<int, long, ExplicitIntHandler1>()
                .AddRequestHandler<int, long, ExplicitIntHandler2>();

            Assert.Single(sc, x => x.ServiceType == typeof(IRequestHandler<int, long>));
            Assert.Single(sc, x => x.ServiceType == typeof(IRequestAllHandler<int, long>));
            Assert.Equal(2, sc.Count(x => x.ServiceType == typeof(IRequestHandlerCore<int, long>)));

            using var scope = sc.BuildServiceProvider().CreateScope();
            Assert.Equal(12L, scope.ServiceProvider.GetRequiredService<IRequestHandler<int, long>>().Invoke(10));
            Assert.Equal(new[] { 11L, 12L }, scope.ServiceProvider.GetRequiredService<IRequestAllHandler<int, long>>().InvokeAll(10));
        }

        [Fact]
        public async Task AddAsyncRequestHandlerClosed()
        {
            var sc = new ServiceCollection();
            sc.AddMessagePipe(x => x.EnableAutoRegistration = false)
                .AddAsyncRequestHandler<ExplicitRequest, ExplicitResponse, ExplicitAsyncHandler>();

            Assert.Single(sc, x => x.ServiceType == typeof(IAsyncRequestHandler<ExplicitRequest, ExplicitResponse>));
            Assert.Single(sc, x => x.ServiceType == typeof(IAsyncRequestAllHandler<ExplicitRequest, ExplicitResponse>));

            using var scope = sc.BuildServiceProvider().CreateScope();
            var response = await scope.ServiceProvider.GetRequiredService<IAsyncRequestHandler<ExplicitRequest, ExplicitResponse>>().InvokeAsync(new ExplicitRequest(10));
            Assert.Equal(11, response.Value);

            var responses = await scope.ServiceProvider.GetRequiredService<IAsyncRequestAllHandler<ExplicitRequest, ExplicitResponse>>().InvokeAllAsync(new ExplicitRequest(10));
            Assert.Equal(11, Assert.Single(responses).Value);

            Assert.Equal(typeof(ExplicitAsyncHandler), AsyncRequestHandlerRegistory.Get(typeof(ExplicitRequest).FullName!, typeof(ExplicitResponse).FullName!));
        }

        [Fact]
        public void AddAsyncRequestHandlerRegistersToRegistory()
        {
            // AddAsyncRequestHandler<T> must register the handler type for IRemoteRequestHandler.
            TestHelper.BuildServiceProvider3(
                x => x.EnableAutoRegistration = false,
                x => x.AddAsyncRequestHandler<ExplicitAsyncHandler2>());

            Assert.Equal(typeof(ExplicitAsyncHandler2), AsyncRequestHandlerRegistory.Get(typeof(ExplicitRequest2).FullName!, typeof(ExplicitResponse).FullName!));
        }

        [IgnoreAutoRegistration]
        public class ExplicitIntHandler1 : IRequestHandler<int, long>
        {
            public long Invoke(int request) => request + 1;
        }

        [IgnoreAutoRegistration]
        public class ExplicitIntHandler2 : IRequestHandler<int, long>
        {
            public long Invoke(int request) => request + 2;
        }

        public record ExplicitRequest(int Value);
        public record ExplicitRequest2(int Value);
        public record ExplicitResponse(int Value);

        [IgnoreAutoRegistration]
        public class ExplicitAsyncHandler : IAsyncRequestHandler<ExplicitRequest, ExplicitResponse>
        {
            public ValueTask<ExplicitResponse> InvokeAsync(ExplicitRequest request, CancellationToken cancellationToken = default)
            {
                return new ValueTask<ExplicitResponse>(new ExplicitResponse(request.Value + 1));
            }
        }

        [IgnoreAutoRegistration]
        public class ExplicitAsyncHandler2 : IAsyncRequestHandler<ExplicitRequest2, ExplicitResponse>
        {
            public ValueTask<ExplicitResponse> InvokeAsync(ExplicitRequest2 request, CancellationToken cancellationToken = default)
            {
                return new ValueTask<ExplicitResponse>(new ExplicitResponse(request.Value + 1));
            }
        }
    }
}
