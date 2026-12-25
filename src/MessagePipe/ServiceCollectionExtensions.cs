using MessagePipe;
using MessagePipe.Internal;
#if !UNITY_2018_3_OR_NEWER
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
#endif
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;

#if !UNITY_2018_3_OR_NEWER
namespace Microsoft.Extensions.DependencyInjection
#else
namespace MessagePipe
#endif
{
    /// <summary>
    /// An interface for configuring MessagePipe services.
    /// </summary>
    public interface IMessagePipeBuilder
    {
        IServiceCollection Services { get; }
    }

    public class MessagePipeBuilder : IMessagePipeBuilder
    {
        public IServiceCollection Services { get; }

        public MessagePipeBuilder(IServiceCollection services)
        {
            Services = services;
        }
    }

    public static class ServiceCollectionExtensions
    {
        public static IMessagePipeBuilder AddMessagePipe(this IServiceCollection services)
        {
            return AddMessagePipe(services, _ => { });
        }

        public static IMessagePipeBuilder AddMessagePipe(this IServiceCollection services, Action<MessagePipeOptions> configure)
        {
            var options = new MessagePipeOptions();
            configure(options);
            services.AddSingleton(options); // add as singleton instance
            services.AddSingleton(typeof(MessagePipeDiagnosticsInfo));
            services.AddSingleton(typeof(EventFactory));

            // filters.
            // attribute and order is deterministic at compile, so use Singleton lifetime of cache.
            services.AddSingleton(typeof(AttributeFilterProvider<MessageHandlerFilterAttribute>));
            services.AddSingleton(typeof(AttributeFilterProvider<AsyncMessageHandlerFilterAttribute>));
            services.AddSingleton(typeof(AttributeFilterProvider<RequestHandlerFilterAttribute>));
            services.AddSingleton(typeof(AttributeFilterProvider<AsyncRequestHandlerFilterAttribute>));
            services.AddSingleton(typeof(FilterAttachedMessageHandlerFactory));
            services.AddSingleton(typeof(FilterAttachedAsyncMessageHandlerFactory));
            services.AddSingleton(typeof(FilterAttachedRequestHandlerFactory));
            services.AddSingleton(typeof(FilterAttachedAsyncRequestHandlerFactory));
            AddGlobalFilters(services, options);

#if !UNITY_2018_3_OR_NEWER || (MESSAGEPIPE_OPENGENERICS_SUPPORT && UNITY_2022_1_OR_NEWER)
            // open generics implemntations(.NET Only)

            {
                var lifetime = options.InstanceLifetime; // pubsub lifetime

                // keyless PubSub
                services.Add(typeof(MessageBrokerCore<>), lifetime);
                services.Add(typeof(IPublisher<>), typeof(MessageBroker<>), lifetime);
                services.Add(typeof(ISubscriber<>), typeof(MessageBroker<>), lifetime);
                services.Add(typeof(BufferedMessageBrokerCore<>), lifetime);
                services.Add(typeof(IBufferedPublisher<>), typeof(BufferedMessageBroker<>), lifetime);
                services.Add(typeof(IBufferedSubscriber<>), typeof(BufferedMessageBroker<>), lifetime);

                // keyless-variation
                services.Add(typeof(SingletonMessageBrokerCore<>), InstanceLifetime.Singleton);
                services.Add(typeof(ISingletonPublisher<>), typeof(SingletonMessageBroker<>), InstanceLifetime.Singleton);
                services.Add(typeof(ISingletonSubscriber<>), typeof(SingletonMessageBroker<>), InstanceLifetime.Singleton);
                services.Add(typeof(ScopedMessageBrokerCore<>), InstanceLifetime.Scoped);
                services.Add(typeof(IScopedPublisher<>), typeof(ScopedMessageBroker<>), InstanceLifetime.Scoped);
                services.Add(typeof(IScopedSubscriber<>), typeof(ScopedMessageBroker<>), InstanceLifetime.Scoped);

                // keyless PubSub async
                services.Add(typeof(AsyncMessageBrokerCore<>), lifetime);
                services.Add(typeof(IAsyncPublisher<>), typeof(AsyncMessageBroker<>), lifetime);
                services.Add(typeof(IAsyncSubscriber<>), typeof(AsyncMessageBroker<>), lifetime);
                services.Add(typeof(BufferedAsyncMessageBrokerCore<>), lifetime);
                services.Add(typeof(IBufferedAsyncPublisher<>), typeof(BufferedAsyncMessageBroker<>), lifetime);
                services.Add(typeof(IBufferedAsyncSubscriber<>), typeof(BufferedAsyncMessageBroker<>), lifetime);

                // keyless-async-variation
                services.Add(typeof(SingletonAsyncMessageBrokerCore<>), InstanceLifetime.Singleton);
                services.Add(typeof(ISingletonAsyncPublisher<>), typeof(SingletonAsyncMessageBroker<>), InstanceLifetime.Singleton);
                services.Add(typeof(ISingletonAsyncSubscriber<>), typeof(SingletonAsyncMessageBroker<>), InstanceLifetime.Singleton);
                services.Add(typeof(ScopedAsyncMessageBrokerCore<>), InstanceLifetime.Scoped);
                services.Add(typeof(IScopedAsyncPublisher<>), typeof(ScopedAsyncMessageBroker<>), InstanceLifetime.Scoped);
                services.Add(typeof(IScopedAsyncSubscriber<>), typeof(ScopedAsyncMessageBroker<>), InstanceLifetime.Scoped);

                // keyed PubSub
                services.Add(typeof(MessageBrokerCore<,>), lifetime);
                services.Add(typeof(IPublisher<,>), typeof(MessageBroker<,>), lifetime);
                services.Add(typeof(ISubscriber<,>), typeof(MessageBroker<,>), lifetime);

                // keyed-variation
                services.Add(typeof(SingletonMessageBrokerCore<,>), InstanceLifetime.Singleton);
                services.Add(typeof(ISingletonPublisher<,>), typeof(SingletonMessageBroker<,>), InstanceLifetime.Singleton);
                services.Add(typeof(ISingletonSubscriber<,>), typeof(SingletonMessageBroker<,>), InstanceLifetime.Singleton);
                services.Add(typeof(ScopedMessageBrokerCore<,>), InstanceLifetime.Scoped);
                services.Add(typeof(IScopedPublisher<,>), typeof(ScopedMessageBroker<,>), InstanceLifetime.Scoped);
                services.Add(typeof(IScopedSubscriber<,>), typeof(ScopedMessageBroker<,>), InstanceLifetime.Scoped);

                // keyed PubSub async
                services.Add(typeof(AsyncMessageBrokerCore<,>), lifetime);
                services.Add(typeof(IAsyncPublisher<,>), typeof(AsyncMessageBroker<,>), lifetime);
                services.Add(typeof(IAsyncSubscriber<,>), typeof(AsyncMessageBroker<,>), lifetime);

                // keyed-async-variation
                services.Add(typeof(SingletonAsyncMessageBrokerCore<,>), InstanceLifetime.Singleton);
                services.Add(typeof(ISingletonAsyncPublisher<,>), typeof(SingletonAsyncMessageBroker<,>), InstanceLifetime.Singleton);
                services.Add(typeof(ISingletonAsyncSubscriber<,>), typeof(SingletonAsyncMessageBroker<,>), InstanceLifetime.Singleton);
                services.Add(typeof(ScopedAsyncMessageBrokerCore<,>), InstanceLifetime.Scoped);
                services.Add(typeof(IScopedAsyncPublisher<,>), typeof(ScopedAsyncMessageBroker<,>), InstanceLifetime.Scoped);
                services.Add(typeof(IScopedAsyncSubscriber<,>), typeof(ScopedAsyncMessageBroker<,>), InstanceLifetime.Scoped);
            }

            var lifetime2 = options.RequestHandlerLifetime; // requesthandler lifetime

#endif
#if !UNITY_2018_3_OR_NEWER
            // RequestHandler
            services.Add(typeof(IRequestHandler<,>), typeof(RequestHandler<,>), lifetime2);
            services.Add(typeof(IAsyncRequestHandler<,>), typeof(AsyncRequestHandler<,>), lifetime2);

            // RequestAll
            services.Add(typeof(IRequestAllHandler<,>), typeof(RequestAllHandler<,>), lifetime2);
            services.Add(typeof(IAsyncRequestAllHandler<,>), typeof(AsyncRequestAllHandler<,>), lifetime2);
            
            // auto registration is .NET only.
            if (options.EnableAutoRegistration)
            {
                AddRequestHandlerAndFilterFromAutoRegistration(services, options, lifetime2);
            }

#endif

            return new MessagePipeBuilder(services);
        }

        [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Global filter types are added only by AddGlobal***Filter of MessagePipeOptions, these are annotated to preserve the public constructors.")]
        static void AddGlobalFilters(IServiceCollection services, MessagePipeOptions options)
        {
            foreach (var item in options.GetGlobalFilterTypes())
            {
                services.TryAddTransient(item); // filter itself is Transient
            }
        }

#if !UNITY_2018_3_OR_NEWER

        public static IMessagePipeBuilder AddMessageHandlerFilter<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(this IMessagePipeBuilder builder)
            where T : class, IMessageHandlerFilter
        {
            builder.Services.TryAddTransient<T>();
            return builder;
        }

        public static IMessagePipeBuilder AddAsyncMessageHandlerFilter<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(this IMessagePipeBuilder builder)
            where T : class, IAsyncMessageHandlerFilter
        {
            builder.Services.TryAddTransient<T>();
            return builder;
        }

        public static IMessagePipeBuilder AddRequestHandlerFilter<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(this IMessagePipeBuilder builder)
            where T : class, IRequestHandlerFilter
        {
            builder.Services.TryAddTransient<T>();
            return builder;
        }

        public static IMessagePipeBuilder AddAsyncRequestHandlerFilter<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(this IMessagePipeBuilder builder)
            where T : class, IAsyncRequestHandlerFilter
        {
            builder.Services.TryAddTransient<T>();
            return builder;
        }

        public static IMessagePipeBuilder AddRequestHandler(this IMessagePipeBuilder builder, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces)] Type type)
        {
            return AddRequestHandlerCore(builder, type, typeof(IRequestHandlerCore<,>));
        }

        public static IMessagePipeBuilder AddRequestHandler<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces)] T>(this IMessagePipeBuilder builder)
            where T : IRequestHandler
        {
            return AddRequestHandler(builder, typeof(T));
        }

        public static IMessagePipeBuilder AddAsyncRequestHandler(this IMessagePipeBuilder builder, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces)] Type type)
        {
            return AddRequestHandlerCore(builder, type, typeof(IAsyncRequestHandlerCore<,>));
        }

        public static IMessagePipeBuilder AddAsyncRequestHandler<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces)] T>(this IMessagePipeBuilder builder)
            where T : IAsyncRequestHandler
        {
            return AddAsyncRequestHandler(builder, typeof(T));
        }

        static IMessagePipeBuilder AddRequestHandlerCore(IMessagePipeBuilder builder, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces)] Type type, Type coreType)
        {
            var options = GetOptions(builder);
            var isAsync = (coreType == typeof(IAsyncRequestHandlerCore<,>));

            var registered = false;
            foreach (var interfaceType in type.GetInterfaces())
            {
                if (interfaceType.IsGenericType && interfaceType.GetGenericTypeDefinition() == coreType)
                {
                    var iType = interfaceType;
                    if (type.IsGenericType && !type.IsConstructedGenericType)
                    {
                        if (!interfaceType.GetGenericArguments().All(x => x.IsGenericParameter))
                        {
                            throw new ArgumentException("partial open generic type is not supported. Type:" + type.FullName);
                        }

                        iType = interfaceType.GetGenericTypeDefinition();
                    }

                    registered = true;
                    builder.Services.Add(iType, type, options.RequestHandlerLifetime);
                }
            }

            if (!registered)
            {
                throw new ArgumentException($"{type.FullName} does not implement {coreType.Name.Replace("Core", "")}.");
            }
            else if (isAsync)
            {
                AsyncRequestHandlerRegistory.Add(type);
            }

            return builder;
        }

        /// <summary>
        /// Register the request handler with closed IRequestHandler[TRequest, TResponse] and IRequestAllHandler[TRequest, TResponse].
        /// In NativeAOT, open generics can not be resolved if TRequest or TResponse is value type, so requires this explicit registration.
        /// </summary>
        public static IMessagePipeBuilder AddRequestHandler<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(this IMessagePipeBuilder builder)
            where THandler : class, IRequestHandlerCore<TRequest, TResponse>
        {
            var lifetime = GetOptions(builder).RequestHandlerLifetime;

            builder.Services.Add(typeof(IRequestHandlerCore<TRequest, TResponse>), typeof(THandler), lifetime);
            builder.Services.TryAdd(typeof(IRequestHandler<TRequest, TResponse>), typeof(RequestHandler<TRequest, TResponse>), lifetime);
            builder.Services.TryAdd(typeof(IRequestAllHandler<TRequest, TResponse>), typeof(RequestAllHandler<TRequest, TResponse>), lifetime);

            return builder;
        }

        /// <summary>
        /// Register the async request handler with closed IAsyncRequestHandler[TRequest, TResponse] and IAsyncRequestAllHandler[TRequest, TResponse].
        /// In NativeAOT, open generics can not be resolved if TRequest or TResponse is value type, so requires this explicit registration.
        /// </summary>
        public static IMessagePipeBuilder AddAsyncRequestHandler<TRequest, TResponse, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(this IMessagePipeBuilder builder)
            where THandler : class, IAsyncRequestHandlerCore<TRequest, TResponse>
        {
            var lifetime = GetOptions(builder).RequestHandlerLifetime;

            builder.Services.Add(typeof(IAsyncRequestHandlerCore<TRequest, TResponse>), typeof(THandler), lifetime);
            builder.Services.TryAdd(typeof(IAsyncRequestHandler<TRequest, TResponse>), typeof(AsyncRequestHandler<TRequest, TResponse>), lifetime);
            builder.Services.TryAdd(typeof(IAsyncRequestAllHandler<TRequest, TResponse>), typeof(AsyncRequestAllHandler<TRequest, TResponse>), lifetime);

            AsyncRequestHandlerRegistory.Add(typeof(TRequest), typeof(TResponse), typeof(THandler));
            return builder;
        }

        /// <summary>
        /// Register closed IPublisher[TMessage] and ISubscriber[TMessage](includes Async/Buffered and Singleton/Scoped variations).
        /// In NativeAOT, open generics can not be resolved if TMessage is value type, so requires this explicit registration.
        /// </summary>
        public static IMessagePipeBuilder AddMessageBroker<TMessage>(this IMessagePipeBuilder builder)
        {
            var services = builder.Services;
            var lifetime = GetOptions(builder).InstanceLifetime;

            // keyless PubSub
            services.TryAdd(typeof(MessageBrokerCore<TMessage>), lifetime);
            services.TryAdd(typeof(IPublisher<TMessage>), typeof(MessageBroker<TMessage>), lifetime);
            services.TryAdd(typeof(ISubscriber<TMessage>), typeof(MessageBroker<TMessage>), lifetime);
            services.TryAdd(typeof(BufferedMessageBrokerCore<TMessage>), lifetime);
            services.TryAdd(typeof(IBufferedPublisher<TMessage>), typeof(BufferedMessageBroker<TMessage>), lifetime);
            services.TryAdd(typeof(IBufferedSubscriber<TMessage>), typeof(BufferedMessageBroker<TMessage>), lifetime);

            // keyless-variation
            services.TryAdd(typeof(SingletonMessageBrokerCore<TMessage>), InstanceLifetime.Singleton);
            services.TryAdd(typeof(ISingletonPublisher<TMessage>), typeof(SingletonMessageBroker<TMessage>), InstanceLifetime.Singleton);
            services.TryAdd(typeof(ISingletonSubscriber<TMessage>), typeof(SingletonMessageBroker<TMessage>), InstanceLifetime.Singleton);
            services.TryAdd(typeof(ScopedMessageBrokerCore<TMessage>), InstanceLifetime.Scoped);
            services.TryAdd(typeof(IScopedPublisher<TMessage>), typeof(ScopedMessageBroker<TMessage>), InstanceLifetime.Scoped);
            services.TryAdd(typeof(IScopedSubscriber<TMessage>), typeof(ScopedMessageBroker<TMessage>), InstanceLifetime.Scoped);

            // keyless PubSub async
            services.TryAdd(typeof(AsyncMessageBrokerCore<TMessage>), lifetime);
            services.TryAdd(typeof(IAsyncPublisher<TMessage>), typeof(AsyncMessageBroker<TMessage>), lifetime);
            services.TryAdd(typeof(IAsyncSubscriber<TMessage>), typeof(AsyncMessageBroker<TMessage>), lifetime);
            services.TryAdd(typeof(BufferedAsyncMessageBrokerCore<TMessage>), lifetime);
            services.TryAdd(typeof(IBufferedAsyncPublisher<TMessage>), typeof(BufferedAsyncMessageBroker<TMessage>), lifetime);
            services.TryAdd(typeof(IBufferedAsyncSubscriber<TMessage>), typeof(BufferedAsyncMessageBroker<TMessage>), lifetime);

            // keyless-async-variation
            services.TryAdd(typeof(SingletonAsyncMessageBrokerCore<TMessage>), InstanceLifetime.Singleton);
            services.TryAdd(typeof(ISingletonAsyncPublisher<TMessage>), typeof(SingletonAsyncMessageBroker<TMessage>), InstanceLifetime.Singleton);
            services.TryAdd(typeof(ISingletonAsyncSubscriber<TMessage>), typeof(SingletonAsyncMessageBroker<TMessage>), InstanceLifetime.Singleton);
            services.TryAdd(typeof(ScopedAsyncMessageBrokerCore<TMessage>), InstanceLifetime.Scoped);
            services.TryAdd(typeof(IScopedAsyncPublisher<TMessage>), typeof(ScopedAsyncMessageBroker<TMessage>), InstanceLifetime.Scoped);
            services.TryAdd(typeof(IScopedAsyncSubscriber<TMessage>), typeof(ScopedAsyncMessageBroker<TMessage>), InstanceLifetime.Scoped);

            return builder;
        }

        /// <summary>
        /// Register closed IPublisher[TKey, TMessage] and ISubscriber[TKey, TMessage](includes Async and Singleton/Scoped variations).
        /// In NativeAOT, open generics can not be resolved if TKey or TMessage is value type, so requires this explicit registration.
        /// </summary>
        public static IMessagePipeBuilder AddMessageBroker<TKey, TMessage>(this IMessagePipeBuilder builder)
            where TKey : notnull
        {
            var services = builder.Services;
            var lifetime = GetOptions(builder).InstanceLifetime;

            // keyed PubSub
            services.TryAdd(typeof(MessageBrokerCore<TKey, TMessage>), lifetime);
            services.TryAdd(typeof(IPublisher<TKey, TMessage>), typeof(MessageBroker<TKey, TMessage>), lifetime);
            services.TryAdd(typeof(ISubscriber<TKey, TMessage>), typeof(MessageBroker<TKey, TMessage>), lifetime);

            // keyed-variation
            services.TryAdd(typeof(SingletonMessageBrokerCore<TKey, TMessage>), InstanceLifetime.Singleton);
            services.TryAdd(typeof(ISingletonPublisher<TKey, TMessage>), typeof(SingletonMessageBroker<TKey, TMessage>), InstanceLifetime.Singleton);
            services.TryAdd(typeof(ISingletonSubscriber<TKey, TMessage>), typeof(SingletonMessageBroker<TKey, TMessage>), InstanceLifetime.Singleton);
            services.TryAdd(typeof(ScopedMessageBrokerCore<TKey, TMessage>), InstanceLifetime.Scoped);
            services.TryAdd(typeof(IScopedPublisher<TKey, TMessage>), typeof(ScopedMessageBroker<TKey, TMessage>), InstanceLifetime.Scoped);
            services.TryAdd(typeof(IScopedSubscriber<TKey, TMessage>), typeof(ScopedMessageBroker<TKey, TMessage>), InstanceLifetime.Scoped);

            // keyed PubSub async
            services.TryAdd(typeof(AsyncMessageBrokerCore<TKey, TMessage>), lifetime);
            services.TryAdd(typeof(IAsyncPublisher<TKey, TMessage>), typeof(AsyncMessageBroker<TKey, TMessage>), lifetime);
            services.TryAdd(typeof(IAsyncSubscriber<TKey, TMessage>), typeof(AsyncMessageBroker<TKey, TMessage>), lifetime);

            // keyed-async-variation
            services.TryAdd(typeof(SingletonAsyncMessageBrokerCore<TKey, TMessage>), InstanceLifetime.Singleton);
            services.TryAdd(typeof(ISingletonAsyncPublisher<TKey, TMessage>), typeof(SingletonAsyncMessageBroker<TKey, TMessage>), InstanceLifetime.Singleton);
            services.TryAdd(typeof(ISingletonAsyncSubscriber<TKey, TMessage>), typeof(SingletonAsyncMessageBroker<TKey, TMessage>), InstanceLifetime.Singleton);
            services.TryAdd(typeof(ScopedAsyncMessageBrokerCore<TKey, TMessage>), InstanceLifetime.Scoped);
            services.TryAdd(typeof(IScopedAsyncPublisher<TKey, TMessage>), typeof(ScopedAsyncMessageBroker<TKey, TMessage>), InstanceLifetime.Scoped);
            services.TryAdd(typeof(IScopedAsyncSubscriber<TKey, TMessage>), typeof(ScopedAsyncMessageBroker<TKey, TMessage>), InstanceLifetime.Scoped);

            return builder;
        }

        public static IMessagePipeBuilder AddInMemoryDistributedMessageBroker(this IMessagePipeBuilder builder)
        {
            var lifetime = GetOptions(builder).InstanceLifetime;
            builder.Services.Add(typeof(IDistributedPublisher<,>), typeof(InMemoryDistributedPublisher<,>), lifetime);
            builder.Services.Add(typeof(IDistributedSubscriber<,>), typeof(InMemoryDistributedSubscriber<,>), lifetime);

            return builder;
        }

        /// <summary>
        /// Register closed IDistributedPublisher[TKey, TMessage] and IDistributedSubscriber[TKey, TMessage] of in-memory, includes AddMessageBroker[TKey, TMessage].
        /// In NativeAOT, open generics can not be resolved if TKey or TMessage is value type, so requires this explicit registration.
        /// </summary>
        public static IMessagePipeBuilder AddInMemoryDistributedMessageBroker<TKey, TMessage>(this IMessagePipeBuilder builder)
            where TKey : notnull
        {
            var lifetime = GetOptions(builder).InstanceLifetime;

            builder.AddMessageBroker<TKey, TMessage>();
            builder.Services.TryAdd(typeof(IDistributedPublisher<TKey, TMessage>), typeof(InMemoryDistributedPublisher<TKey, TMessage>), lifetime);
            builder.Services.TryAdd(typeof(IDistributedSubscriber<TKey, TMessage>), typeof(InMemoryDistributedSubscriber<TKey, TMessage>), lifetime);

            return builder;
        }

        static MessagePipeOptions GetOptions(IMessagePipeBuilder builder)
        {
            var options = builder.Services.FirstOrDefault(x => x.ServiceType == typeof(MessagePipeOptions));
            if (options == null)
            {
                throw new ArgumentException($"Not yet added MessagePipeOptions, please call services.AddMessagePipe() before.");
            }

            return (MessagePipeOptions)options.ImplementationInstance!;
        }

        static ServiceLifetime ToServiceLifetime(InstanceLifetime lifetime)
        {
            return (lifetime == InstanceLifetime.Scoped) ? ServiceLifetime.Scoped
                 : (lifetime == InstanceLifetime.Singleton) ? ServiceLifetime.Singleton
                 : ServiceLifetime.Transient;
        }

        internal static void Add(this IServiceCollection services, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type serviceType, InstanceLifetime lifetime)
        {
            services.Add(new ServiceDescriptor(serviceType, serviceType, ToServiceLifetime(lifetime)));
        }

        internal static void Add(this IServiceCollection services, Type serviceType, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type implementationType, InstanceLifetime lifetime)
        {
            services.Add(new ServiceDescriptor(serviceType, implementationType, ToServiceLifetime(lifetime)));
        }

        static void TryAdd(this IServiceCollection services, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type serviceType, InstanceLifetime lifetime)
        {
            services.TryAdd(new ServiceDescriptor(serviceType, serviceType, ToServiceLifetime(lifetime)));
        }

        static void TryAdd(this IServiceCollection services, Type serviceType, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type implementationType, InstanceLifetime lifetime)
        {
            services.TryAdd(new ServiceDescriptor(serviceType, implementationType, ToServiceLifetime(lifetime)));
        }

        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Auto registration is disabled by default when dynamic code is not supported(NativeAOT). In trimmed application, the handlers and filters should be registered explicitly.")]
        static void AddRequestHandlerAndFilterFromAutoRegistration(IServiceCollection services, MessagePipeOptions options, InstanceLifetime requestHandlerLifetime)
        {
            // auto register filter and requesthandler
            // request handler is option's lifetime, filter is transient
            if (options.autoregistrationAssemblies == null && options.autoregistrationTypes == null)
            {
                AddRequestHandlerAndFilterFromTypes(services, requestHandlerLifetime, TypeCollector.CollectFromCurrentDomain());
            }
            else
            {
                var fromAssemblies = (options.autoregistrationAssemblies != null)
                    ? TypeCollector.CollectFromAssemblies(options.autoregistrationAssemblies)
                    : Enumerable.Empty<Type>();
                var types = options.autoregistrationTypes ?? Enumerable.Empty<Type>();

                AddRequestHandlerAndFilterFromTypes(services, requestHandlerLifetime, fromAssemblies.Concat(types).Distinct());
            }
        }

        [RequiresUnreferencedCode(TypeCollector.RequiresUnreferencedCodeMessage)]
        static void AddRequestHandlerAndFilterFromTypes(IServiceCollection services, InstanceLifetime requestHandlerLifetime, IEnumerable<Type> targetTypes)
        {
            foreach (var objectType in targetTypes)
            {
                if (objectType.IsInterface || objectType.IsAbstract) continue;
                if (objectType.GetCustomAttributes(typeof(IgnoreAutoRegistration), false).Length != 0) continue;

                foreach (var interfaceType in objectType.GetInterfaces())
                {
                    if (interfaceType.IsGenericType && interfaceType.GetGenericTypeDefinition() == typeof(IRequestHandlerCore<,>))
                    {
                        if (!objectType.IsGenericType || objectType.IsConstructedGenericType)
                        {
                            services.Add(interfaceType, objectType, requestHandlerLifetime);
                        }
                        else if (interfaceType.GetGenericArguments().All(x => x.IsGenericParameter))
                        {
                            services.Add(typeof(IRequestHandlerCore<,>), objectType, requestHandlerLifetime);
                        }
                        continue;
                    }

                    if (interfaceType.IsGenericType && interfaceType.GetGenericTypeDefinition() == typeof(IAsyncRequestHandlerCore<,>))
                    {
                        if (!objectType.IsGenericType || objectType.IsConstructedGenericType)
                        {
                            services.Add(interfaceType, objectType, requestHandlerLifetime);
                        }
                        else if (interfaceType.GetGenericArguments().All(x => x.IsGenericParameter))
                        {
                            services.Add(typeof(IAsyncRequestHandlerCore<,>), objectType, requestHandlerLifetime);
                        }

                        AsyncRequestHandlerRegistory.Add(objectType);
                        continue;
                    }
                }

                foreach (var baseType in objectType.GetBaseTypes())
                {
                    if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == typeof(MessageHandlerFilter<>))
                    {
                        services.TryAddTransient(objectType);
                        goto NEXT_TYPE;
                    }

                    if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == typeof(AsyncMessageHandlerFilter<>))
                    {
                        services.TryAddTransient(objectType);
                        goto NEXT_TYPE;
                    }

                    if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == typeof(RequestHandlerFilter<,>))
                    {
                        services.TryAddTransient(objectType);
                        goto NEXT_TYPE;
                    }

                    if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == typeof(AsyncRequestHandlerFilter<,>))
                    {
                        services.TryAddTransient(objectType);
                        goto NEXT_TYPE;
                    }
                }

            NEXT_TYPE:
                continue;
            }
        }
#endif
    }
}