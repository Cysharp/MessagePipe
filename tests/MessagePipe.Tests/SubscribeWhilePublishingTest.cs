using Microsoft.Extensions.DependencyInjection;
using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace MessagePipe.Tests
{
    // The handler subscribed while publishing must not receive the message that is being published.
    public class SubscribeWhilePublishingTest
    {
        readonly IServiceProvider provider = TestHelper.BuildServiceProvider();

        [Fact]
        public void FirstAsyncLoop()
        {
            var publisher = provider.GetRequiredService<IPublisher<int>>();
            var subscriber = provider.GetRequiredService<ISubscriber<int>>();

            var count = 0;
            async Task Loop()
            {
                while (true)
                {
                    await subscriber.FirstAsync(CancellationToken.None).ConfigureAwait(false); // continue in Publish
                    count++;
                }
            }

            _ = Loop();
            for (int i = 1; i <= 20; i++)
            {
                publisher.Publish(i);
                Assert.Equal(i, count);
            }
        }

        [Fact]
        public void KeyedFirstAsyncLoop()
        {
            var publisher = provider.GetRequiredService<IPublisher<string, int>>();
            var subscriber = provider.GetRequiredService<ISubscriber<string, int>>();

            var count = 0;
            async Task Loop()
            {
                while (true)
                {
                    await subscriber.FirstAsync("a", CancellationToken.None).ConfigureAwait(false); // continue in Publish
                    count++;
                }
            }

            _ = Loop();
            for (int i = 1; i <= 20; i++)
            {
                publisher.Publish("a", i);
                Assert.Equal(i, count);
            }
        }

        [Fact]
        public void SubscribeAgainInHandler()
        {
            var publisher = provider.GetRequiredService<IPublisher<int>>();
            var subscriber = provider.GetRequiredService<ISubscriber<int>>();

            var count = 0;
            var others = 0;
            IDisposable subscription = null;
            void Handle(int _)
            {
                count++;
                subscription.Dispose();
                subscription = subscriber.Subscribe(Handle);
            }

            subscription = subscriber.Subscribe(Handle);
            subscriber.Subscribe(_ => others++);
            for (int i = 1; i <= 20; i++)
            {
                publisher.Publish(i);
                Assert.Equal(i, count);
                Assert.Equal(i, others);
            }
        }

        [Theory]
        [InlineData(AsyncPublishStrategy.Sequential)]
        [InlineData(AsyncPublishStrategy.Parallel)]
        public async Task Async(AsyncPublishStrategy strategy)
        {
            var publisher = provider.GetRequiredService<IAsyncPublisher<int>>();
            var subscriber = provider.GetRequiredService<IAsyncSubscriber<int>>();
            var keyedPublisher = provider.GetRequiredService<IAsyncPublisher<string, int>>();
            var keyedSubscriber = provider.GetRequiredService<IAsyncSubscriber<string, int>>();

            var count = 0;
            IDisposable subscription = null;
            async ValueTask Handle(int _, CancellationToken __)
            {
                count++;
                subscription.Dispose();
                subscription = subscriber.Subscribe(Handle);
                await Task.Yield();
            }

            var keyedCount = 0;
            IDisposable keyedSubscription = null;
            async ValueTask HandleKeyed(int _, CancellationToken __)
            {
                keyedCount++;
                keyedSubscription.Dispose();
                keyedSubscription = keyedSubscriber.Subscribe("a", HandleKeyed);
                await Task.Yield();
            }

            subscription = subscriber.Subscribe(Handle);
            keyedSubscription = keyedSubscriber.Subscribe("a", HandleKeyed);
            for (int i = 1; i <= 20; i++)
            {
                await publisher.PublishAsync(i, strategy);
                Assert.Equal(i, count);
                await keyedPublisher.PublishAsync("a", i, strategy);
                Assert.Equal(i, keyedCount);
            }

            publisher.Publish(21);
            Assert.Equal(21, count);
            keyedPublisher.Publish("a", 21);
            Assert.Equal(21, keyedCount);
        }
    }
}
