using MessagePipe.Internal;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace MessagePipe.Tests
{
    public class WhenAllTest
    {
        static FreeList<IAsyncMessageHandler<int>>.Entry[] ToEntries(IAsyncMessageHandler<int>[] handlers)
        {
            return handlers.Select(x => new FreeList<IAsyncMessageHandler<int>>.Entry { Value = x }).ToArray();
        }

        [Fact]
        public async Task OkWhenAll()
        {
            var handlers = Enumerable.Range(1, 10)
                .Select((x, i) => (i % 2 == 0) ? null : new AsyncHandler { DelaySpan = (TimeSpan.FromMilliseconds(1000 - (i * 100))) })
                .Select((x, i) => (i == 3) ? (IAsyncMessageHandler<int>)new CompletedHandler() : x)
                .ToArray();

            await new AsyncHandlerWhenAll<int>(ToEntries(handlers), 0, 999, CancellationToken.None);

            Assert.Equal(new[] { 999, 999, 999, 999, 999 }, handlers.OfType<ICheck>().Select(x => x.ReceivedMessage));

            // again(use pool?)
            handlers = Enumerable.Range(1, 10)
              .Select((x, i) => (i % 2 == 0) ? null : new AsyncHandler { DelaySpan = TimeSpan.FromSeconds(1) })
              .Select((x, i) => (i == 3) ? (IAsyncMessageHandler<int>)new CompletedHandler() : x)
              .ToArray();

            await new AsyncHandlerWhenAll<int>(ToEntries(handlers), 0, 999, CancellationToken.None);

            Assert.Equal(new[] { 999, 999, 999, 999, 999 }, handlers.OfType<ICheck>().Select(x => x.ReceivedMessage));
        }

        [Fact]
        public async Task WithExceptionWhenAll()
        {
            var handlers = Enumerable.Range(1, 10)
                .Select(i => (i % 2 == 0) ? null : new AsyncHandler { DelaySpan = TimeSpan.FromSeconds(1) })
                .Select((x, i) => (i == 3) ? (IAsyncMessageHandler<int>)new CompletedHandler() : x)
                .Select((x, i) => (i == 4) ? new ExceptionHandler() : x)
                .ToArray();

            await Assert.ThrowsAsync<WhenAllTestException>(async () =>
               await new AsyncHandlerWhenAll<int>(ToEntries(handlers), 0, 999, CancellationToken.None));
        }

        [Fact]
        public async Task RequestWhenAll()
        {
            var handlers = Enumerable.Range(1, 10)
                .Select(i => new AsyncHandler2 { DelaySpan = (TimeSpan.FromMilliseconds(1000 - (i * 100))) })
                .Select((x, i) => (i == 3) ? (IAsyncRequestHandler<int, int>)new CompletedHandler2() : x)
                .ToArray();

            var xs = await new AsyncRequestHandlerWhenAll<int, int>(handlers, 10, CancellationToken.None);

            Assert.Equal(new[] { 100, 100, 100, 100, 100, 100, 100, 100, 100, 100 }, xs);

            // again(use pool?)
            handlers = Enumerable.Range(1, 10)
               .Select(i => new AsyncHandler2 { DelaySpan = (TimeSpan.FromMilliseconds(1000 - (i * 100))) })
               .Select((x, i) => (i == 3) ? (IAsyncRequestHandler<int, int>)new CompletedHandler2() : x)
               .ToArray();


            xs = await new AsyncRequestHandlerWhenAll<int, int>(handlers, 10, CancellationToken.None);

            Assert.Equal(new[] { 100, 100, 100, 100, 100, 100, 100, 100, 100, 100 }, xs);
        }

        [Fact]
        public async Task RequestWhenAllWithException()
        {
            var handlers = Enumerable.Range(1, 10)
                .Select(i => new AsyncHandler2 { DelaySpan = (TimeSpan.FromMilliseconds(1000 - (i * 100))) })
                .Select((x, i) => (i == 3) ? (IAsyncRequestHandler<int, int>)new CompletedHandler2() : x)
                .Select((x, i) => (i == 4) ? new ExceptionHandler2() : x)
                .ToArray();

            await Assert.ThrowsAsync<WhenAllTestException>(async () =>
               await new AsyncRequestHandlerWhenAll<int, int>(handlers, 999, CancellationToken.None));
        }
    }

    public interface ICheck
    {
        int ReceivedMessage { get; }
    }

    class WhenAllTestException : Exception
    {

    }

    class AsyncHandler : IAsyncMessageHandler<int>, ICheck
    {
        public TimeSpan DelaySpan { get; set; }
        public int ReceivedMessage { get; private set; }

        public async ValueTask HandleAsync(int message, CancellationToken cancellationToken)
        {
            await Task.Delay(DelaySpan);
            ReceivedMessage = message;
        }
    }

    class ExceptionHandler : IAsyncMessageHandler<int>, ICheck
    {
        public int ReceivedMessage { get; private set; }

        public async ValueTask HandleAsync(int message, CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(400));
            throw new WhenAllTestException();
        }
    }

    class CompletedHandler : IAsyncMessageHandler<int>, ICheck
    {
        public int ReceivedMessage { get; private set; }

        public ValueTask HandleAsync(int message, CancellationToken cancellationToken)
        {
            ReceivedMessage = message;
            return default;
        }
    }


    class AsyncHandler2 : IAsyncRequestHandler<int, int>
    {
        public TimeSpan DelaySpan { get; set; }

        public async ValueTask<int> InvokeAsync(int message, CancellationToken cancellationToken)
        {
            await Task.Delay(DelaySpan);
            return message * message;
        }
    }

    class ExceptionHandler2 : IAsyncRequestHandler<int, int>
    {
        public async ValueTask<int> InvokeAsync(int message, CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(400));
            throw new WhenAllTestException();
        }
    }

    class CompletedHandler2 : IAsyncRequestHandler<int, int>
    {
        public ValueTask<int> InvokeAsync(int message, CancellationToken cancellationToken)
        {
            return ValueTask.FromResult(message * message);
        }
    }
}
