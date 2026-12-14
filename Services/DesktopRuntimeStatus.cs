using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SteamLuaManager.Services;

internal static class DesktopRuntimeStatus
{
    internal const string DownloadUrl = "https://dotnet.microsoft.com/download/dotnet/8.0";

    internal static bool IsInstalled()
    {
        var architecture = RuntimeInformation.ProcessArchitecture.ToString();
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var roots = new[]
        {
            Environment.GetEnvironmentVariable($"DOTNET_ROOT_{architecture.ToUpperInvariant()}"),
            Environment.GetEnvironmentVariable("DOTNET_ROOT"),
            ReadRegisteredRoot(architecture),
            string.IsNullOrEmpty(programFiles) ? null : Path.Combine(programFiles, "dotnet")
        };

        return roots.Any(root => !string.IsNullOrWhiteSpace(root) && HasDesktopRuntime(root));
    }

    internal static bool HasDesktopRuntime(string root)
    {
        if (!Path.IsPathFullyQualified(root)) return false;

        var framework = Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App");
        try
        {
            return Directory.Exists(framework) && Directory.EnumerateDirectories(framework)
                .Any(path => Version.TryParse(Path.GetFileName(path), out var version) &&
                    version.Major == 8 && version.Minor == 0 &&
                    File.Exists(Path.Combine(path, "PresentationFramework.dll")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private static string? ReadRegisteredRoot(string architecture)
    {
        try
        {
            using var registry = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,
                Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32);
            using var key = registry.OpenSubKey($@"SOFTWARE\dotnet\Setup\InstalledVersions\{architecture.ToLowerInvariant()}");
            return key?.GetValue("InstallLocation") as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }
}
