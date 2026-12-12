using System.IO;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;

namespace WinCoreManager.Tests;

/// <summary>
/// E15A-B04: NtRenameKey bugchecked Windows build 26300 (0x3B in nt!CmpKeySecurityIncrementReferenceCount,
/// 2026-12-11). These guards keep RegRenameKey, NtRenameKey and ZwRenameKey out of every project, script, assembly
/// and shipped binary, whatever the declaration form: DllImport, LibraryImport, a wrapper, a delegate obtained from
/// GetProcAddress or NativeLibrary, or a PowerShell Add-Type. They read text and metadata only and never call the kernel.
/// Documentation may name the functions; comments may too, because a comment cannot call anything.
/// </summary>
public sealed class RegistryRenameGuardTests
{
    // Built at run time so this file's own string literals do not trip the binary scan of the test output.
    internal static readonly string[] Forbidden = new[] { "Reg", "Nt", "Zw" }.Select(prefix => prefix + "Rename" + "Key").ToArray();
    private static readonly Regex Token = new(@"\b(?:Reg|Nt|Zw)Rename" + "Key" + @"\w*", RegexOptions.CultureInvariant);

    [Fact]
    public void No_source_file_or_script_reaches_a_key_rename()
    {
        var root = BenchmarkScoringTests.RepoRoot();
        var self = Path.GetFullPath(Path.Combine(root, "tests", "WinCoreManager.Tests", "RegistryRenameGuardTests.cs"));
        var extensions = new HashSet<string>([".cs", ".ps1", ".psm1", ".cmd", ".bat", ".py", ".xaml", ".csproj", ".props", ".targets", ".json"],
            StringComparer.OrdinalIgnoreCase);
        var files = new[] { "src", "tests", "tools" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(root, "*", SearchOption.TopDirectoryOnly))
            .Where(path => extensions.Contains(Path.GetExtension(path)) &&
                !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" or ".artifacts" or "TestResults") &&
                !string.Equals(Path.GetFullPath(path), self, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.True(files.Length > 500, $"Only {files.Length} files scanned under {root}.");

        var hits = files.SelectMany(path => Token.Matches(StripComments(File.ReadAllText(path), Path.GetExtension(path)))
            .Select(match => $"{Path.GetRelativePath(root, path)}: {match.Value}")).ToArray();
        Assert.Empty(hits);
    }

    [Fact]
    public void No_solution_assembly_imports_or_names_a_key_rename()
    {
        var assemblies = Directory.EnumerateFiles(AppContext.BaseDirectory, "WinCore*.dll").ToArray();
        Assert.Contains(assemblies, path => Path.GetFileName(path) == "WinCoreManager.dll");
        Assert.Contains(assemblies, path => Path.GetFileName(path) == "WinCoreManager.Tests.dll");
        var imports = new List<string>();
        var strings = new List<string>();
        foreach (var path in assemblies)
        {
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata) continue;
            var reader = pe.GetMetadataReader();
            // DllImport, and the DllImport stubs the LibraryImport generator emits, are method imports in metadata.
            foreach (var handle in reader.MethodDefinitions)
            {
                var import = reader.GetMethodDefinition(handle).GetImport();
                if (!import.Name.IsNil) imports.Add($"{Path.GetFileName(path)}: {reader.GetString(import.Name)}");
            }
            // A name passed to GetProcAddress, NativeLibrary.GetExport or Add-Type lives in the user string heap.
            if (Path.GetFileName(path) == "WinCoreManager.Tests.dll") continue;
            var next = MetadataTokens.UserStringHandle(1);
            while (!next.IsNil)
            {
                var text = reader.GetUserString(next);
                if (Forbidden.Any(name => text.Contains(name, StringComparison.Ordinal))) strings.Add($"{Path.GetFileName(path)}: {text}");
                next = reader.GetNextHandle(next);
            }
        }
        Assert.Contains(imports, entry => entry.EndsWith(": NtDeleteKey", StringComparison.Ordinal));
        Assert.DoesNotContain(imports, entry => Forbidden.Any(name => entry.EndsWith(": " + name, StringComparison.Ordinal)));
        Assert.Empty(strings);
    }

    [Fact]
    public void No_shipped_binary_in_the_test_output_contains_a_key_rename_name()
    {
        // The test assembly holds the guard's own literals; it is not shipped and its imports are checked above.
        var binaries = Directory.EnumerateFiles(AppContext.BaseDirectory, "*", SearchOption.AllDirectories)
            .Where(path => Path.GetExtension(path).ToLowerInvariant() is ".dll" or ".exe" &&
                Path.GetFileName(path) != "WinCoreManager.Tests.dll")
            .ToArray();
        Assert.Contains(binaries, path => Path.GetFileName(path) == "WinCoreManager.dll");
        Assert.Empty(binaries.Where(ContainsForbiddenName).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("[DllImport(\"advapi32.dll\")] static extern int X(); // Reg" + "RenameKey\nint y;", ".cs", false)]
    [InlineData("/// <summary>without Reg" + "RenameKey</summary>\nint y;", ".cs", false)]
    [InlineData("var url = \"https://example\"; // Nt" + "RenameKey", ".cs", false)]
    [InlineData("[DllImport(\"advapi32.dll\", EntryPoint = \"Reg" + "RenameKey\")] static extern int Move();", ".cs", true)]
    [InlineData("[LibraryImport(\"ntdll.dll\")] private static partial int Nt" + "RenameKey(nint key, nint name);", ".cs", true)]
    [InlineData("var f = NativeLibrary.GetExport(h, \"Zw" + "RenameKey\");", ".cs", true)]
    [InlineData("var s = @\"// not a comment\"; Nt" + "RenameKey(k, n);", ".cs", true)]
    [InlineData("var s = \"\"\"\n// inside a raw string\n\"\"\"; Nt" + "RenameKey(k, n);", ".cs", true)]
    [InlineData("# Reg" + "RenameKey is forbidden\n$x = 1", ".ps1", false)]
    [InlineData("Add-Type -MemberDefinition '[DllImport(\"advapi32.dll\")] public static extern int Reg" + "RenameKey(IntPtr k, string s, string n);'", ".ps1", true)]
    public void Comment_stripping_keeps_code_and_drops_only_comments(string text, string extension, bool expected) =>
        Assert.Equal(expected, Token.IsMatch(StripComments(text, extension)));

    [Fact]
    public void Binary_scan_finds_both_encodings()
    {
        var name = Forbidden[1];
        Assert.True(ContainsForbiddenName(Encoding.ASCII.GetBytes("xx" + name + "yy")));
        Assert.True(ContainsForbiddenName(Encoding.Unicode.GetBytes("xx" + name + "yy")));
        Assert.False(ContainsForbiddenName(Encoding.ASCII.GetBytes("NtDeleteKey RegDeleteKeyExW")));
    }

    private static bool ContainsForbiddenName(string path) => ContainsForbiddenName(File.ReadAllBytes(path));

    private static bool ContainsForbiddenName(byte[] bytes) => Forbidden.Any(name =>
        bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(name)) >= 0 || bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(name)) >= 0);

    /// <summary>Removes comments, keeping string literals: C#-like files and PowerShell, the languages that can call Win32.</summary>
    internal static string StripComments(string text, string extension)
    {
        var powershell = extension.Equals(".ps1", StringComparison.OrdinalIgnoreCase) || extension.Equals(".psm1", StringComparison.OrdinalIgnoreCase);
        if (!powershell && !extension.Equals(".cs", StringComparison.OrdinalIgnoreCase)) return text;
        var output = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (powershell)
            {
                if (c == '<' && At(text, i, "<#")) { i = Skip(text, i + 2, "#>"); continue; }
                if (c == '#') { i = SkipLine(text, i); continue; }
                if (c is '\'' or '"') { i = CopyString(text, i, output, c, doubledQuote: true); continue; }
            }
            else
            {
                if (At(text, i, "//")) { i = SkipLine(text, i); continue; }
                if (At(text, i, "/*")) { i = Skip(text, i + 2, "*/"); continue; }
                if (At(text, i, "\"\"\"")) { var end = text.IndexOf("\"\"\"", i + 3, StringComparison.Ordinal); end = end < 0 ? text.Length : end + 3; output.Append(text, i, end - i); i = end - 1; continue; }
                if (c == '@' && At(text, i, "@\"")) { output.Append('@'); i = CopyString(text, i + 1, output, '"', doubledQuote: true); continue; }
                if (c is '"' or '\'') { i = CopyString(text, i, output, c, doubledQuote: false); continue; }
            }
            output.Append(c);
        }
        return output.ToString();

        static bool At(string value, int index, string token) => string.CompareOrdinal(value, index, token, 0, token.Length) == 0;
        static int SkipLine(string value, int index) { var end = value.IndexOf('\n', index); return end < 0 ? value.Length : end - 1; }
        static int Skip(string value, int index, string close) { var end = value.IndexOf(close, index, StringComparison.Ordinal); return end < 0 ? value.Length : end + close.Length - 1; }
        static int CopyString(string value, int index, StringBuilder target, char quote, bool doubledQuote)
        {
            target.Append(value[index]);
            for (var j = index + 1; j < value.Length; j++)
            {
                target.Append(value[j]);
                if (!doubledQuote && value[j] == '\\' && j + 1 < value.Length) { target.Append(value[++j]); continue; }
                if (value[j] != quote) continue;
                if (doubledQuote && j + 1 < value.Length && value[j + 1] == quote) { target.Append(value[++j]); continue; }
                return j;
            }
            return value.Length;
        }
    }
}
