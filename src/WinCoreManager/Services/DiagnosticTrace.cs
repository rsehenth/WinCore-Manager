using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace WinCoreManager.Services;

/// <summary>
/// Opt-in diagnostics for failures that leave no evidence (DFC-02). With WINCORE_DIAGNOSTICS=1 the existing Trace
/// output goes to stderr, which tools/Start-WinCoreDiagnostics.ps1 redirects to a local file. Off by default.
/// </summary>
internal static class DiagnosticTrace
{
    internal const string Variable = "WINCORE_DIAGNOSTICS";

    internal static void EnableFromEnvironment()
    {
        if (Environment.GetEnvironmentVariable(Variable) != "1") return;
        Trace.AutoFlush = true;
        Trace.Listeners.Add(new SanitizingListener(Console.Error));
        Trace.TraceInformation("WinCore diagnostics enabled version={0} pid={1}",
            SelfUpdate.GitHubReleases.InstalledVersion, Environment.ProcessId);
    }

    internal static void Unhandled(string source, Exception ex) => Trace.TraceError("{0}", Describe(source, ex));

    internal static void Operation(string source, Exception ex, string state)
    {
        Trace.TraceError("WinCore operation={0} state={1} {2}", source, state, Describe(source, ex));
    }

    // Do not forward exception messages from external tools or registry values. System messages
    // are derived from error codes and cannot disclose their arguments or response bodies.
    internal static string SafeReason(Exception ex) => ex switch
    {
        Win32Exception error => $"{new Win32Exception(error.NativeErrorCode).Message} (Win32 {error.NativeErrorCode})",
        FileNotFoundException => $"{new FileNotFoundException().Message} (0x{ex.HResult:X8})",
        DirectoryNotFoundException => $"{new DirectoryNotFoundException().Message} (0x{ex.HResult:X8})",
        SelfUpdate.UpdateException update => $"{update.State} (0x{ex.HResult:X8})",
        _ when (ex.HResult & unchecked((int)0xffff0000)) == unchecked((int)0x80070000) =>
            $"{new Win32Exception(ex.HResult & 0xffff).Message} (0x{ex.HResult:X8})",
        _ => $"{ex.GetType().Name} (0x{ex.HResult:X8})",
    };

    internal static string Describe(string source, Exception ex)
    {
        var text = new StringBuilder("WinCore unhandled source=").Append(source);
        var prefix = " ";
        for (var current = ex; current is not null; current = current.InnerException, prefix = Environment.NewLine + "  inner ")
        {
            text.Append(prefix).Append("type=").Append(current.GetType().FullName)
                .Append(" hresult=0x").Append(current.HResult.ToString("X8"));
            if (current is Win32Exception native) text.Append(" win32=").Append(native.NativeErrorCode);
            if (current is FileNotFoundException missing) text.Append(" file=").Append(ResourceName(missing.FileName));
            text.Append(" message=").Append(SafeReason(current));
        }
        return text.Append(Environment.NewLine).Append(new StackTrace(ex, fNeedFileInfo: false)).ToString();
    }

    private static string ResourceName(string? path)
    {
        if (path is null) return "<none>";
        var name = Path.GetFileName(path);
        return name.Length is > 0 and <= 128 && name.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_')
            ? name : "<redacted>";
    }

    internal static string Sanitize(string text)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return profile.Length < 4 ? text : text.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class SanitizingListener(TextWriter writer) : TextWriterTraceListener(writer)
    {
        public override void Write(string? message) => base.Write(message is null ? null : Sanitize(message));
        public override void WriteLine(string? message) => base.WriteLine(message is null ? null : Sanitize(message));
    }
}
