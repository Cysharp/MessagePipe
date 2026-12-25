using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using MessagePipe.Internal;
#if !UNITY_2018_3_OR_NEWER
using Microsoft.Extensions.DependencyInjection;
#endif
namespace MessagePipe
{
    public enum AsyncPublishStrategy
    {
        Parallel, Sequential
    }

    public enum InstanceLifetime
    {
        Singleton, Scoped, Transient
    }

    public enum HandlingSubscribeDisposedPolicy
    {
        Ignore, Throw
    }

    internal static class HandlingSubscribeDisposedPolicyExtensions
    {
        public static IDisposable Handle(this HandlingSubscribeDisposedPolicy policy, string name)
        {
            if (policy == HandlingSubscribeDisposedPolicy.Throw)
            {
                throw new ObjectDisposedException(name);
            }
            return DisposableBag.Empty;
        }
    }

    public sealed class MessagePipeOptions
    {
        /// <summary>AsyncPublisher.PublishAsync's concurrent starategy, default is Parallel.</summary>
        public AsyncPublishStrategy DefaultAsyncPublishStrategy { get; set; }

#if !UNITY_2018_3_OR_NEWER
        /// <summary>
        /// Search the assemblies and register IRequestHandler, IAsyncRequestHandler and filters automatically.
        /// Default is true, but false when dynamic code is not supported(NativeAOT) because the type search by reflection is not compatible with trimming.
        /// In that case, use AddRequestHandler, AddAsyncRequestHandler and Add***Filter of IMessagePipeBuilder to register explicitly.
        /// </summary>
        public bool EnableAutoRegistration { get; set; }

#endif

        /// <summary>For diagnostics usage, enable MessagePipeDiagnosticsInfo.CapturedStacktraces; default is false.</summary>
        public bool EnableCaptureStackTrace { get; set; }

        /// <summary>Choose how work on subscriber.Subscribe when after disposed, default is Ignore.</summary>
        public HandlingSubscribeDisposedPolicy HandlingSubscribeDisposedPolicy { get; set; }

        /// <summary>Default publisher/subscribe's lifetime scope, default is Singleton.</summary>
        public InstanceLifetime InstanceLifetime { get; set; }

        /// <summary>Default IRequestHandler/IAsyncRequestHandler's lifetime scope, default is Scoped.</summary>
        public InstanceLifetime RequestHandlerLifetime { get; set; }

        public MessagePipeOptions()
        {
            this.DefaultAsyncPublishStrategy = AsyncPublishStrategy.Parallel;
            this.InstanceLifetime = InstanceLifetime.Singleton;
            this.RequestHandlerLifetime = InstanceLifetime.Scoped;
            this.EnableCaptureStackTrace = false;
            this.HandlingSubscribeDisposedPolicy = HandlingSubscribeDisposedPolicy.Ignore;
#if !UNITY_2018_3_OR_NEWER
#if NET6_0_OR_GREATER
            this.EnableAutoRegistration = System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported;
#else
            this.EnableAutoRegistration = true;
#endif
            this.autoregistrationAssemblies = null;
            this.autoregistrationTypes = null;
#endif
        }

#if !UNITY_2018_3_OR_NEWER

        // auto-registration

        internal Assembly[]? autoregistrationAssemblies;
        internal Type[]? autoregistrationTypes;

        [RequiresUnreferencedCode(TypeCollector.RequiresUnreferencedCodeMessage)]
        public void SetAutoRegistrationSearchAssemblies(params Assembly[] assemblies)
        {
            autoregistrationAssemblies = assemblies;
        }

        [RequiresUnreferencedCode(TypeCollector.RequiresUnreferencedCodeMessage)]
        public void SetAutoRegistrationSearchTypes(params Type[] types)
        {
            autoregistrationTypes = types;
        }

#endif

        // filters

        internal const string OpenGenericFilterRequiresDynamicCodeMessage = "Open generic filter is closed by MakeGenericType at runtime, the native code for value type message might not be available with NativeAOT. Use the generic version(AddGlobal***Filter<T>) to register closed filter type.";

        internal IEnumerable<Type> GetGlobalFilterTypes()
        {
            foreach (var item in messageHandlerFilters)
            {
                yield return item.FilterType;
            }

            foreach (var item in asyncMessageHandlerFilters)
            {
                yield return item.FilterType;
            }

            foreach (var item in requestHandlerFilters)
            {
                yield return item.FilterType;
            }

            foreach (var item in asyncRequestHandlerFilters)
            {
                yield return item.FilterType;
            }
        }

        // MessageHandlerFilter

        List<FilterDefinition> messageHandlerFilters = new List<FilterDefinition>();

#if !UNITY_2018_3_OR_NEWER

        /// <summary>
        /// If register open generics(typeof(MyFilter&lt;&gt;)) to register all message types.
        /// </summary>
        [RequiresDynamicCode(OpenGenericFilterRequiresDynamicCodeMessage)]
        public void AddGlobalMessageHandlerFilter([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type, int order = 0)
        {
            ValidateFilterType(type, typeof(IMessageHandlerFilter));
            messageHandlerFilters.Add(new MessageHandlerFilterDefinition(type, order, typeof(MessageHandlerFilter<>)));
        }

#endif

        public void AddGlobalMessageHandlerFilter<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(int order = 0)
            where T : IMessageHandlerFilter
        {
            messageHandlerFilters.Add(new MessageHandlerFilterDefinition(typeof(T), order, typeof(MessageHandlerFilter<>)));
        }

        internal (int count, IEnumerable<IMessageHandlerFilter>) GetGlobalMessageHandlerFilters(IServiceProvider provider, Type messageType)
        {
            return (messageHandlerFilters.Count, CreateFilters<IMessageHandlerFilter>(messageHandlerFilters, provider, messageType));
        }

        // AsyncMessageHandlerFilter

        List<FilterDefinition> asyncMessageHandlerFilters = new List<FilterDefinition>();

#if !UNITY_2018_3_OR_NEWER

        /// <summary>
        /// If register open generics(typeof(MyFilter&lt;&gt;)) to register all message types.
        /// </summary>
        [RequiresDynamicCode(OpenGenericFilterRequiresDynamicCodeMessage)]
        public void AddGlobalAsyncMessageHandlerFilter([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type, int order = 0)
        {
            ValidateFilterType(type, typeof(IAsyncMessageHandlerFilter));
            asyncMessageHandlerFilters.Add(new MessageHandlerFilterDefinition(type, order, typeof(AsyncMessageHandlerFilter<>)));
        }

#endif

        public void AddGlobalAsyncMessageHandlerFilter<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(int order = 0)
            where T : IAsyncMessageHandlerFilter
        {
            asyncMessageHandlerFilters.Add(new MessageHandlerFilterDefinition(typeof(T), order, typeof(AsyncMessageHandlerFilter<>)));
        }

        internal (int count, IEnumerable<IAsyncMessageHandlerFilter>) GetGlobalAsyncMessageHandlerFilters(IServiceProvider provider, Type messageType)
        {
            return (asyncMessageHandlerFilters.Count, CreateFilters<IAsyncMessageHandlerFilter>(asyncMessageHandlerFilters, provider, messageType));
        }

        // RequestHandlerFilter

        List<FilterDefinition> requestHandlerFilters = new List<FilterDefinition>();

#if !UNITY_2018_3_OR_NEWER

        /// <summary>
        /// If register open generics(typeof(MyFilter&lt;&gt;)) to register all message types.
        /// </summary>
        [RequiresDynamicCode(OpenGenericFilterRequiresDynamicCodeMessage)]
        public void AddGlobalRequestHandlerFilter([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type, int order = 0)
        {
            ValidateFilterType(type, typeof(IRequestHandlerFilter));
            requestHandlerFilters.Add(new RequestHandlerFilterDefinition(type, order, typeof(RequestHandlerFilter<,>)));
        }

#endif

        public void AddGlobalRequestHandlerFilter<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(int order = 0)
            where T : IRequestHandlerFilter
        {
            requestHandlerFilters.Add(new RequestHandlerFilterDefinition(typeof(T), order, typeof(RequestHandlerFilter<,>)));
        }

        internal (int, IEnumerable<IRequestHandlerFilter>) GetGlobalRequestHandlerFilters(IServiceProvider provider, Type requestType, Type responseType)
        {
            return (requestHandlerFilters.Count, CreateFilters<IRequestHandlerFilter>(requestHandlerFilters, provider, requestType, responseType));
        }

        //  AsyncRequestHandlerFilter

        List<FilterDefinition> asyncRequestHandlerFilters = new List<FilterDefinition>();

#if !UNITY_2018_3_OR_NEWER

        /// <summary>
        /// If register open generics(typeof(MyFilter&lt;&gt;)) to register all message types.
        /// </summary>
        [RequiresDynamicCode(OpenGenericFilterRequiresDynamicCodeMessage)]
        public void AddGlobalAsyncRequestHandlerFilter([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type, int order = 0)
        {
            ValidateFilterType(type, typeof(IAsyncRequestHandlerFilter));
            asyncRequestHandlerFilters.Add(new RequestHandlerFilterDefinition(type, order, typeof(AsyncRequestHandlerFilter<,>)));
        }

#endif

        public void AddGlobalAsyncRequestHandlerFilter<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(int order = 0)
            where T : IAsyncRequestHandlerFilter
        {
            asyncRequestHandlerFilters.Add(new RequestHandlerFilterDefinition(typeof(T), order, typeof(AsyncRequestHandlerFilter<,>)));
        }

        internal (int, IEnumerable<IAsyncRequestHandlerFilter>) GetGlobalAsyncRequestHandlerFilters(IServiceProvider provider, Type requestType, Type responseType)
        {
            return (asyncRequestHandlerFilters.Count, CreateFilters<IAsyncRequestHandlerFilter>(asyncRequestHandlerFilters, provider, requestType, responseType));
        }

        static IEnumerable<T> CreateFilters<T>(List<FilterDefinition> filterDefinitions, IServiceProvider provider, Type messageType)
            where T : IMessagePipeFilter
        {
            if (filterDefinitions.Count == 0) return Array.Empty<T>();
            return CreateFiltersCore<T>(filterDefinitions, provider, messageType);
        }

        static IEnumerable<T> CreateFiltersCore<T>(List<FilterDefinition> filterDefinitions, IServiceProvider provider, Type messageType)
            where T : IMessagePipeFilter
        {
            for (int i = 0; i < filterDefinitions.Count; i++)
            {
                var def = filterDefinitions[i] as MessageHandlerFilterDefinition;
                if (def == null) continue;
                var filterType = def.FilterType;
                if (def.IsOpenGenerics)
                {
                    filterType = MakeGenericFilterType(filterType, messageType);
                }
                else if (def.MessageType != messageType)
                {
                    continue;
                }

                var filter = (T)provider.GetRequiredService(filterType);
                filter.Order = def.Order;
                yield return filter;
            }
        }

        static IEnumerable<T> CreateFilters<T>(List<FilterDefinition> filterDefinitions, IServiceProvider provider, Type requestType, Type responseType)
            where T : IMessagePipeFilter
        {
            if (filterDefinitions.Count == 0) return Array.Empty<T>();
            return CreateFiltersCore<T>(filterDefinitions, provider, requestType, responseType);
        }

        static IEnumerable<T> CreateFiltersCore<T>(List<FilterDefinition> filterDefinitions, IServiceProvider provider, Type requestType, Type responseType)
            where T : IMessagePipeFilter
        {
            for (int i = 0; i < filterDefinitions.Count; i++)
            {
                var def = filterDefinitions[i] as RequestHandlerFilterDefinition;
                if (def == null) continue;
                var filterType = def.FilterType;
                if (def.IsOpenGenerics)
                {
                    filterType = MakeGenericFilterType(filterType, requestType, responseType);
                }
                else if (!(def.RequestType == requestType && def.ResponseType == responseType))
                {
                    continue;
                }

                var filter = (T)provider.GetRequiredService(filterType);
                filter.Order = def.Order;
                yield return filter;
            }
        }

        [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Open generic filter is registered only by AddGlobal***Filter(Type) which is annotated with RequiresDynamicCode.")]
        [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "The constructors of open generic filter are preserved by the annotation of AddGlobal***Filter(Type).")]
        static Type MakeGenericFilterType(Type openGenericFilterType, params Type[] typeArguments)
        {
            return openGenericFilterType.MakeGenericType(typeArguments);
        }

        void ValidateFilterType(Type type, Type filterType)
        {
            if (!filterType.IsAssignableFrom(type))
            {
                throw new ArgumentException($"{type.FullName} is not {filterType.Name}");
            }
        }
    }
}