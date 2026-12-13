using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace WinCoreManager.Localization;

internal static class PackagedSpanishResources
{
    // The RC.27 updater allows DLLs at the package root, but does not recognize Spanish directories.
    // The release packager moves those satellites without changing their assembly identities.
    [ModuleInitializer]
    internal static void Register() => AssemblyLoadContext.Default.Resolving += Resolve;

    private static Assembly? Resolve(AssemblyLoadContext context, AssemblyName requested)
    {
        if (requested.CultureName is not ("es" or "es-ES") ||
            requested.Name is not { } name || !name.EndsWith(".resources", StringComparison.Ordinal) ||
            name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_')))
            return null;

        var path = Path.Combine(AppContext.BaseDirectory, $"{name}.{requested.CultureName}.dll");
        return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
    }
}
