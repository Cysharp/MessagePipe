using ConsoleAppFramework;
using MessagePipe;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace InterprocessServer
{
    class Program : ConsoleAppBase
    {
        static void Main(string[] args)
        {
            //var isServer = args[0] == "SERVER";
            // var isServer = true;
            // Console.WriteLine(args[0]);

            Host.CreateDefaultBuilder()
                .ConfigureServices(x =>
                {
                    x.AddMessagePipe()
                        .AddNamedPipeInterprocess("messagepipe-pipe");
                })
                .RunConsoleAppFrameworkAsync<Program>(args);
        }

        public async Task RunA(IDistributedPublisher<string, int> publisher)
        {
            await publisher.PublishAsync("foo", 100);
        }

        public async Task RunB(IDistributedSubscriber<string, int> subscriber)
        {
            await subscriber.SubscribeAsync("foo", x =>
            {
                Console.WriteLine(x);
            });
        }



        public async Task RunClient(IRemoteRequestHandler<int, string> handler)
        {
            var v = await handler.InvokeAsync(100);
            Console.WriteLine(v); // "ECHO:100"
        }


    }


    public class MyAsyncHandler : IAsyncRequestHandler<int, string>
    {
        public async ValueTask<string> InvokeAsync(int request, CancellationToken cancellationToken = default)
        {
            await Task.Delay(1);
            return "ECHO:" + request.ToString();
        }
    }
}
