#nullable enable
using System;

namespace ObFramework.Editor.Core
{
    /// <summary>One View/VC/resource-key registration after validation and resource key resolution.</summary>
    public sealed class UIRegistryResolvedEntry
    {
        public UIRegistryResolvedEntry(
            string viewTypeFullName,
            string windowTypeFullName,
            string viewTypeShortName,
            string resourceKey)
        {
            ViewTypeFullName = viewTypeFullName ?? throw new ArgumentNullException(nameof(viewTypeFullName));
            WindowTypeFullName = windowTypeFullName ?? throw new ArgumentNullException(nameof(windowTypeFullName));
            ViewTypeShortName = viewTypeShortName ?? throw new ArgumentNullException(nameof(viewTypeShortName));
            ResourceKey = resourceKey ?? throw new ArgumentNullException(nameof(resourceKey));
        }

        /// <summary>Fully qualified View type.</summary>
        public string ViewTypeFullName { get; }

        /// <summary>Fully qualified window controller type.</summary>
        public string WindowTypeFullName { get; }

        /// <summary>View type name used for resource key rule/override lookup.</summary>
        public string ViewTypeShortName { get; }

        /// <summary>Resolved engine asset key (override, else <c>resourceKeyFormat</c> with <c>{view}</c> replaced).</summary>
        public string ResourceKey { get; }
    }
}
