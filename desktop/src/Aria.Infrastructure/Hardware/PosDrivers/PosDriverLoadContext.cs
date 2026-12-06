using System.Reflection;
using System.Runtime.Loader;

namespace Aria.Infrastructure.Hardware.PosDrivers;

/// <summary>
/// Isolated AssemblyLoadContext per PSP driver folder so multiple PSPs shipping
/// different versions of pec.pcpos.dll or Newtonsoft.Json.dll never collide.
/// </summary>
public sealed class PosDriverLoadContext(string driverFolder, string sharedFolder)
    : AssemblyLoadContext(name: $"PosDriver:{Path.GetFileName(driverFolder)}", isCollectible: false)
{
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var fileName = $"{assemblyName.Name}.dll";

        var localCandidate = Path.Combine(driverFolder, fileName);
        if (File.Exists(localCandidate))
            return LoadFromAssemblyPath(localCandidate);

        var sharedCandidate = Path.Combine(sharedFolder, fileName);
        if (File.Exists(sharedCandidate))
            return LoadFromAssemblyPath(sharedCandidate);

        return null;
    }
}
