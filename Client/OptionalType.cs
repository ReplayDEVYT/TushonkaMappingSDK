using System;
using System.IO;

namespace mizmii.CustomMapLoader
{
    // Harmony's fallback for a missing type enumerates all generated IL2CPP types.
    // A missing soft dependency must not force unrelated interop types to load.
    internal static class OptionalType
    {
        internal static Type Find(string fullName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.IsDynamic) continue;
                try
                {
                    var type = assembly.GetType(fullName, throwOnError: false, ignoreCase: false);
                    if (type != null) return type;
                }
                catch (Exception ex) when (ex is TypeLoadException or FileNotFoundException or FileLoadException or BadImageFormatException)
                {
                    // A forwarded type can reference a missing optional assembly.
                }
            }
            return null;
        }
    }
}
