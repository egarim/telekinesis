using System.Diagnostics;
using Telekinesis.Medium;

namespace Telekinesis.Cli;

/// <summary>
/// Discovers a running application's Medium manifest (issue #28, Phase 2): locate the
/// sidecar <c>telekinesis.medium.json</c> next to the app's executable (process id →
/// main module path → sibling manifest). Returns null when the app is not Medium-enabled
/// or the process is gone/inaccessible — resolution must never break on discovery.
/// </summary>
public static class MediumDiscovery
{
    public static MediumManifest? TryLoad(string applicationId)
    {
        if (!applicationId.StartsWith("pid:", StringComparison.Ordinal) ||
            !int.TryParse(applicationId.AsSpan(4), out var pid))
            return null;

        try
        {
            var exe = Process.GetProcessById(pid).MainModule?.FileName;
            if (string.IsNullOrEmpty(exe)) return null;
            return MediumManifestFile.TryLoad(Path.GetDirectoryName(exe))
                ?? (ManagedAppOf(pid, exe) is { } app ? MediumManifestFile.TryLoad(Path.GetDirectoryName(app)) : null);
        }
        catch
        {
            // Process gone or inaccessible — treat as not Medium-enabled.
            return null;
        }
    }

    /// <summary>
    /// For an app started as <c>dotnet App.dll</c> the executable is the shared host, so the manifest is beside the
    /// assembly on its command line. Linux only: there the command line and working directory can simply be read.
    /// </summary>
    private static string? ManagedAppOf(int pid, string exe)
    {
        if (!OperatingSystem.IsLinux() || Path.GetFileNameWithoutExtension(exe) != "dotnet") return null;
        var cwd = new DirectoryInfo($"/proc/{pid}/cwd").ResolveLinkTarget(returnFinalTarget: true)?.FullName;
        return AssemblyOnCommandLine(File.ReadAllText($"/proc/{pid}/cmdline").Split('\0'), cwd);
    }

    internal static string? AssemblyOnCommandLine(string[] args, string? cwd)
    {
        var dll = args.Skip(1).FirstOrDefault(a => a.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
        return dll is null ? null : Path.IsPathRooted(dll) ? dll : cwd is null ? null : Path.GetFullPath(dll, cwd);
    }
}
