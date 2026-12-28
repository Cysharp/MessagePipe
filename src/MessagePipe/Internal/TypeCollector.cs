#if !UNITY_2018_3_OR_NEWER

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;

namespace MessagePipe.Internal
{
    internal static class TypeCollector
    {
        internal const string RequiresUnreferencedCodeMessage = "Auto registration searches the types of assemblies by reflection and the types might be removed when trimming. Use AddRequestHandler, AddAsyncRequestHandler and Add***Filter of IMessagePipeBuilder to register explicitly.";

        [RequiresUnreferencedCode(RequiresUnreferencedCodeMessage)]
        public static IEnumerable<Type> CollectFromCurrentDomain()
        {
            var wellKnownIgnoreAssemblies = new[]
            {
                "netstandard",
                "System.*",
                "Microsoft.Win32.*",
                "Microsoft.Extensions.*",
                "Microsoft.AspNetCore",
                "Microsoft.AspNetCore.*",
                "Grpc.*",
                "MessagePack",
                "MessagePack.*",
                "MagicOnion.Server",
                "MagicOnion.Server.*",
                "MagicOnion.Client",
                "MagicOnion.Client.*",
                "MagicOnion.Abstractions",
                "MagicOnion.Shared",
            };

            var assemblies = AppDomain.CurrentDomain.GetAssemblies()
                .Where(x => x.GetName().Name != "MessagePipe" && x.GetName().Name != "MessagePipe.Redis")
                .Where(x =>
                {
                    return !wellKnownIgnoreAssemblies.Any(y =>
                    {
                        if (y.EndsWith("*"))
                        {
                            return x.GetName().Name!.StartsWith(y.Substring(0, y.Length - 1));
                        }
                        else
                        {
                            return x.GetName().Name == y;
                        }
                    });
                });

            return CollectFromAssemblies(assemblies);
        }

        [RequiresUnreferencedCode(RequiresUnreferencedCodeMessage)]
        public static IEnumerable<Type> CollectFromAssemblies(IEnumerable<Assembly> searchAssemblies)
        {
            var types = searchAssemblies
                .Where(x => x.GetName().Name != "MessagePipe" && x.GetName().Name != "MessagePipe.Redis")
                .SelectMany(x =>
                {
                    try
                    {
                        return x.GetTypes();
                    }
                    catch (ReflectionTypeLoadException ex)
                    {
                        return ex.Types.Where(t => t != null);
                    }
                })
                .Where(x => x != null);

            return types!;
        }

        
    }
}

#endif