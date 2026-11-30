using System.ComponentModel;
using System.IO;
using WinCoreManager.Services;

namespace WinCoreManager.Tests;

public sealed class DiagnosticTraceTests
{
    [Fact]
    public void Sanitize_hides_the_user_profile_in_any_case()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var text = $"Could not find file '{profile.ToUpperInvariant()}\\AppData\\x.json' near {profile}\\Desktop";

        var clean = DiagnosticTrace.Sanitize(text);

        Assert.DoesNotContain(profile, clean, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(@"Could not find file '%USERPROFILE%\AppData\x.json' near %USERPROFILE%\Desktop", clean);
    }

    [Fact]
    public void Describe_tells_a_pathless_file_error_apart_from_a_win32_error()
    {
        var pathless = DiagnosticTrace.Describe("dispatcher", new FileNotFoundException());
        var native = DiagnosticTrace.Describe("dispatcher", new IOException("outer", new Win32Exception(2)));

        Assert.StartsWith("WinCore unhandled source=dispatcher type=System.IO.FileNotFoundException hresult=0x80070002 file=<none>",
            pathless, StringComparison.Ordinal);
        Assert.Contains("Unable to find the specified file.", pathless, StringComparison.Ordinal);
        Assert.StartsWith("WinCore unhandled source=dispatcher type=System.IO.IOException", native, StringComparison.Ordinal);
        Assert.Contains("inner type=System.ComponentModel.Win32Exception hresult=0x80004005 win32=2", native, StringComparison.Ordinal);
    }

    [Fact]
    public void Describe_keeps_a_missing_resource_name_and_omits_exception_payloads()
    {
        const string sensitive = "token=synthetic-secret";
        var output = DiagnosticTrace.Describe("start", new IOException(sensitive,
            new FileNotFoundException(sensitive, @"C:\Private\WinCoreManager.dll")));
        Assert.Contains("file=WinCoreManager.dll", output, StringComparison.Ordinal);
        Assert.DoesNotContain(sensitive, output, StringComparison.Ordinal);
        Assert.DoesNotContain(@"C:\Private", output, StringComparison.Ordinal);
    }
}
