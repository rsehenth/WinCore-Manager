namespace WinCoreManager.Services.Uninstaller;

internal enum RegistryResidueStructure { Leaf, ConfigurationTree, Protocol }

internal sealed record RegistryResidueTreeMember(string RelativePath, long LastWrite, string ValuesDigest, string SecurityDigest);

internal static class RegistryResidueTree
{
    internal const int MaxDepth = 12;
    internal const int MaxNodes = 96;
    internal const int MaxChildren = 16;
    internal const int MaxValues = 32;
    // Keep the serialized payload below the existing two MiB journal limit, including Base64 and JSON.
    internal const int MaxBytes = 768 * 1024;

    internal static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    internal static bool SafeSegment(string name) => name is { Length: > 0 and <= 128 } && name is not ("." or "..") &&
        !name.Any(c => char.IsControl(c) || c is '\\' or '/') && ResidueRegistryInvestigator.SafeConfigurationName(name) &&
        !name.StartsWith("WinCoreQuarantine-", StringComparison.OrdinalIgnoreCase) &&
        !name.StartsWith("Wow6432Node", StringComparison.OrdinalIgnoreCase) &&
        !name.StartsWith("WowAA32Node", StringComparison.OrdinalIgnoreCase);

    internal static string Address(string root, string relative) => relative.Length == 0 ? root : root + "\\" + relative;

    internal static string Owner(string relative) => relative[..Math.Max(0, relative.LastIndexOf('\\'))];

    internal static string Name(string relative) => relative[(relative.LastIndexOf('\\') + 1)..];
}
