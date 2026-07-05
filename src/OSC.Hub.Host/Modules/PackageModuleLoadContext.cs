using System.Reflection;
using System.Runtime.Loader;
using OSC.Hub.Core.Modules;

namespace OSC.Hub.Host.Modules;

public sealed class PackageModuleLoadContext : AssemblyLoadContext
{
    private readonly HubModulePackage _package;
    private static readonly string[] SharedAssemblyPrefixes =
    [
        "OSC.Hub.Abstractions",
        "OSC.Hub.Core",
        "Microsoft.AspNetCore",
        "Microsoft.Extensions",
        "Microsoft.Data.Sqlite",
        "SQLitePCLRaw",
        "Microsoft.Windows",
        "System.",
        "netstandard"
    ];

    public PackageModuleLoadContext(string name, HubModulePackage package) : base(name, isCollectible: true)
    {
        _package = package;
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var name = assemblyName.Name;
        if (name is null)
            return null;

        if (SharedAssemblyPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal)))
        {
            try
            {
                return Default.LoadFromAssemblyName(assemblyName);
            }
            catch
            {
                return null;
            }
        }

        var fileName = name + ".dll";
        if (!_package.TryGetEntry(fileName, out _))
            return null;

        try
        {
            var bytes = _package.ReadEntry(fileName);
            return LoadFromStream(new MemoryStream(bytes));
        }
        catch
        {
            return null;
        }
    }
}
