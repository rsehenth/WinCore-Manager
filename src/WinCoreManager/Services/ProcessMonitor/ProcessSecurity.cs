using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using WinCoreManager.Models;

namespace WinCoreManager.Services.ProcessMonitor;

internal static class ProcessSecurity
{
    private static readonly string[] ProgramRoots =
    [
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
    ];

    internal static IReadOnlyCollection<string>? ReadRegisteredDirectories(CancellationToken token)
    {
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var scope = new ManagementScope(@"\\.\root\SecurityCenter2");
            foreach (var category in new[] { "AntiVirusProduct", "FirewallProduct" })
            {
                token.ThrowIfCancellationRequested();
                using var query = new ManagementObjectSearcher(scope,
                    new ObjectQuery($"SELECT pathToSignedProductExe,pathToSignedReportingExe FROM {category}"),
                    new System.Management.EnumerationOptions { ReturnImmediately = true, Rewindable = false, Timeout = TimeSpan.FromSeconds(2) });
                using var products = query.Get();
                foreach (ManagementBaseObject product in products)
                {
                    using (product)
                    {
                        token.ThrowIfCancellationRequested();
                        var productDirectory = RegistrationDirectory(product["pathToSignedProductExe"] as string);
                        var reportingDirectory = RegistrationDirectory(product["pathToSignedReportingExe"] as string);
                        if (productDirectory is null && reportingDirectory is null) return null;
                        if (productDirectory is not null) directories.Add(productDirectory);
                        if (reportingDirectory is not null) directories.Add(reportingDirectory);
                    }
                }
            }
            return directories;
        }
        catch (Exception error) when (error is ManagementException or COMException or UnauthorizedAccessException
            or System.Security.SecurityException)
        {
            return null;
        }
    }

    internal static bool IsSecurityDirectory(string path, IReadOnlyCollection<string> directories) =>
        directories.Any(directory => ProcessKnowledge.InDirectory(path, directory));

    internal static bool IsKnownSecurityProduct(FileMetadata metadata) =>
        EssentialAppCatalog.Apps.Any(app => app.Category == AppCategory.Security &&
            string.Equals(app.ProductName, metadata.Product, StringComparison.OrdinalIgnoreCase));

    internal static string? RegistrationDirectory(string? executable)
    {
        if (string.IsNullOrWhiteSpace(executable)) return null;
        try
        {
            var path = Environment.ExpandEnvironmentVariables(executable.Trim().Trim('"'));
            if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
                path.AsSpan(2).Contains(':') || !Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                return null;
            path = Path.GetFullPath(path);
            foreach (var root in ProgramRoots)
            {
                if (root.Length == 0 || !ProcessKnowledge.InDirectory(path, root)) continue;
                var segments = path[(root.Length + 1)..].Split('\\');
                // Include the vendor's adjacent tools when the registration is
                // in a vendor directory. Shared containers need a product directory.
                var shared = segments[0].Equals("Common Files", StringComparison.OrdinalIgnoreCase) ||
                    segments[0].Equals("WindowsApps", StringComparison.OrdinalIgnoreCase) ||
                    segments[0].Equals("Microsoft", StringComparison.OrdinalIgnoreCase);
                if (shared) return segments.Length > 2 ? Path.Combine(root, segments[0], segments[1]) : null;
                return segments.Length > 1 ? Path.Combine(root, segments[0]) : null;
            }
            var directory = Path.GetDirectoryName(path);
            return directory == Path.GetPathRoot(path) ? null : directory;
        }
        catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException)
        {
            return null;
        }
    }
}
