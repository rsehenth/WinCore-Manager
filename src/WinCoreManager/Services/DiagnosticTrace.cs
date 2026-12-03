using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace WinCoreManager.Services;

/// <summary>
/// Local, sanitized diagnostics for failures that otherwise leave insufficient evidence (DFC-02).
/// Unhandled errors record structured context (stage, UTC timestamp, assembly/site, origin, sanitized message and stack)
/// to Trace and, in normal application runs, a bounded local crash log under Data\Diagnostics.
/// Setting WINCORE_DIAGNOSTICS=1 additionally enables stderr/file Trace output and a strictly filtered,
/// capped FirstChanceException observer for missing-file and loader errors without altering exception flow.
/// </summary>
internal static partial class DiagnosticTrace
{
    internal const string Variable = "WINCORE_DIAGNOSTICS";
    internal const string FileVariable = "WINCORE_DIAGNOSTICS_FILE";
    internal const string CrashLogFileName = "unhandled-errors.log";
    internal const int MaxCrashLogBytes = 64 * 1024;
    internal const int MaxFirstChanceEvents = 32;
    internal const int MaxPathlessFirstChanceEvents = 16;
    private const int MaxInnerNodes = 8;
    private const int MaxDetailLength = 240;

    private static readonly Lock s_fileLock = new();
    private static readonly string DefaultMissingFileMessage = new FileNotFoundException().Message;
    private static readonly string? OsHrMissingFileMessage = Marshal.GetExceptionForHR(unchecked((int)0x80070002))?.Message;

    private static string s_stage = "init";
    private static string? s_crashDirectory;
    private static int s_diagnosticsEnabled;
    private static int s_firstChanceCount;
    private static int s_pathlessCount;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> s_seenSignatures = new();
    [ThreadStatic] private static bool t_inFirstChance;

    internal static string Stage => Volatile.Read(ref s_stage);

    internal static void SetStage(string stage)
    {
        if (!string.IsNullOrWhiteSpace(stage))
            Volatile.Write(ref s_stage, stage);
    }

    internal static void ConfigureCrashDirectory(string? directory) =>
        Volatile.Write(ref s_crashDirectory, string.IsNullOrWhiteSpace(directory) ? null : directory);

    internal static void EnableFromEnvironment()
    {
        if (Environment.GetEnvironmentVariable(Variable) != "1") return;
        if (Interlocked.Exchange(ref s_diagnosticsEnabled, 1) == 1) return;

        Trace.AutoFlush = true;
        Trace.Listeners.Add(new SanitizingListener(Console.Error));
        if (Environment.GetEnvironmentVariable(FileVariable) is { Length: > 0 } tracePath)
        {
            TryAddFileListener(tracePath);
        }

        AppDomain.CurrentDomain.FirstChanceException += OnFirstChanceException;
        Trace.TraceInformation("WinCore diagnostics enabled version={0} pid={1} stage={2}",
            SelfUpdate.GitHubReleases.InstalledVersion, Environment.ProcessId, Stage);
    }

    internal static void Unhandled(string source, Exception ex)
    {
        string described;
        try
        {
            described = Sanitize(Describe(source, ex));
        }
        catch (Exception describeError)
        {
            // The report must never replace the failure it describes (ShowFatalError runs this before its dialog).
            described = FormattableString.Invariant(
                $"WinCore unhandled source={source} type={ex.GetType().FullName} hresult=0x{ex.HResult:X8} stage={Stage} at={DateTimeOffset.UtcNow:O} describe-failed={describeError.GetType().Name}");
        }
        Trace.TraceError("{0}", described);
        AppendCrashLog(described);
    }

    internal static void Operation(string source, Exception ex, string state)
    {
        Trace.TraceError("WinCore operation={0} state={1} {2}", source, state, Describe(source, ex));
    }

    internal static bool IsTargetFirstChance(Exception ex) => ex is
        FileNotFoundException or
        DirectoryNotFoundException or
        DllNotFoundException or
        BadImageFormatException or
        TypeLoadException or
        Win32Exception { NativeErrorCode: 2 or 3 or 126 };

    internal static void ResetFirstChanceCounterForTesting()
    {
        Volatile.Write(ref s_firstChanceCount, 0);
        Volatile.Write(ref s_pathlessCount, 0);
        s_seenSignatures.Clear();
    }

    // The DFC-02 signature is a FileNotFoundException with no file name. Those keep their own budget, so the
    // routine handled probes (lock/marker/cache files, which carry a name) can never exhaust it.
    private static bool IsPathless(Exception ex) => ex is FileNotFoundException { FileName: null };

    internal static bool TryFormatFirstChance(Exception ex, out string formatted, int skipFrames = 1)
    {
        formatted = string.Empty;
        if (!IsTargetFirstChance(ex)) return false;

        var pathless = IsPathless(ex);
        if (!pathless)
        {
            // Repeated handled probes of the same file add noise, not evidence.
            var signature = $"{ex.GetType().Name}|{(ex as FileNotFoundException)?.FileName}|{ex.TargetSite}";
            if (!s_seenSignatures.TryAdd(signature, 0)) return false;
        }

        var limit = pathless ? MaxPathlessFirstChanceEvents : MaxFirstChanceEvents;
        var index = pathless ? Interlocked.Increment(ref s_pathlessCount) : Interlocked.Increment(ref s_firstChanceCount);
        if (index > limit)
        {
            if (index == limit + 1)
            {
                formatted = FormattableString.Invariant(
                    $"WinCore first-chance limit reached max={limit} pathless={pathless} stage={Stage} at={DateTimeOffset.UtcNow:O}");
                return true;
            }
            return false;
        }

        var builder = new StringBuilder("WinCore first-chance index=").Append(index.ToString(CultureInfo.InvariantCulture));
        AppendExceptionFields(builder, " ", ex, DateTimeOffset.UtcNow);
        builder.Append(Environment.NewLine).Append(Sanitize(new StackTrace(skipFrames, fNeedFileInfo: false).ToString()));
        formatted = Sanitize(builder.ToString());
        return true;
    }

    private static void OnFirstChanceException(object? sender, FirstChanceExceptionEventArgs e)
    {
        if (t_inFirstChance) return;
        t_inFirstChance = true;
        try
        {
            if (TryFormatFirstChance(e.Exception, out var formatted, skipFrames: 2))
            {
                Trace.TraceWarning("{0}", formatted);
            }
        }
        catch
        {
            // Never interfere with the application's exception propagation.
        }
        finally
        {
            t_inFirstChance = false;
        }
    }

    // Do not forward raw exception messages from external tools or registry values into UI dialogs.
    // System messages are derived from error codes and cannot disclose their arguments or response bodies.
    internal static string SafeReason(Exception ex) => ex switch
    {
        Win32Exception error => $"{new Win32Exception(error.NativeErrorCode).Message} (Win32 {error.NativeErrorCode})",
        FileNotFoundException => $"{DefaultMissingFileMessage} (0x{ex.HResult:X8})",
        DirectoryNotFoundException => $"{new DirectoryNotFoundException().Message} (0x{ex.HResult:X8})",
        SelfUpdate.UpdateException update => $"{update.State} (0x{ex.HResult:X8})",
        _ when (ex.HResult & unchecked((int)0xffff0000)) == unchecked((int)0x80070000) =>
            $"{new Win32Exception(ex.HResult & 0xffff).Message} (0x{ex.HResult:X8})",
        _ => $"{ex.GetType().Name} (0x{ex.HResult:X8})",
    };

    internal static string ClassifyOrigin(Exception ex) => ex switch
    {
        FileNotFoundException missing when missing.FusionLog is { Length: > 0 } ||
            missing.Message.StartsWith("Could not load file or assembly", StringComparison.Ordinal) ||
            IsAssemblyDisplayName(missing.FileName) => "assembly-bind",
        FileNotFoundException missing when missing.FileName is null &&
            string.Equals(missing.Message, DefaultMissingFileMessage, StringComparison.Ordinal) => "pathless-default",
        FileNotFoundException missing when missing.FileName is null &&
            OsHrMissingFileMessage is not null &&
            string.Equals(missing.Message, OsHrMissingFileMessage, StringComparison.Ordinal) => "os-hresult",
        FileNotFoundException { FileName: not null } => "file-path",
        FileNotFoundException => "custom",
        DirectoryNotFoundException => "directory-missing",
        DllNotFoundException => "native-dll",
        BadImageFormatException => "bad-image",
        TypeLoadException => "type-load",
        Win32Exception native => FormattableString.Invariant($"win32-{native.NativeErrorCode}"),
        _ when ex.HResult == unchecked((int)0x88985003) => "dwrite-filenotfound",
        _ => "runtime",
    };

    internal static string Describe(string source, Exception ex) => Describe(source, ex, DateTimeOffset.UtcNow);

    internal static string Describe(string source, Exception ex, DateTimeOffset timestamp)
    {
        var text = new StringBuilder("WinCore unhandled source=").Append(source);
        AppendExceptionFields(text, " ", ex, timestamp);

        var visited = new HashSet<Exception>(ReferenceEqualityComparer.Instance) { ex };
        var queue = new Queue<Exception>();
        EnqueueChildren(ex, queue, visited);
        while (queue.Count > 0 && visited.Count <= MaxInnerNodes + 1)
        {
            var child = queue.Dequeue();
            AppendExceptionFields(text, Environment.NewLine + "  inner ", child, timestamp: null);
            if (visited.Count <= MaxInnerNodes)
                EnqueueChildren(child, queue, visited);
        }

        text.Append(Environment.NewLine).Append(FormatStackTrace(ex));
        return text.ToString();
    }

    private static void EnqueueChildren(Exception node, Queue<Exception> queue, HashSet<Exception> visited)
    {
        if (node is AggregateException aggregate)
        {
            foreach (var inner in aggregate.InnerExceptions)
            {
                if (inner is not null && visited.Add(inner))
                    queue.Enqueue(inner);
            }
        }
        else if (node.InnerException is { } inner && visited.Add(inner))
        {
            queue.Enqueue(inner);
        }
    }

    private static void AppendExceptionFields(StringBuilder text, string prefix, Exception current, DateTimeOffset? timestamp)
    {
        text.Append(prefix).Append("type=").Append(current.GetType().FullName)
            .Append(" hresult=0x").Append(current.HResult.ToString("X8", CultureInfo.InvariantCulture));
        if (current is Win32Exception native) text.Append(" win32=").Append(native.NativeErrorCode.ToString(CultureInfo.InvariantCulture));
        if (current is FileNotFoundException missing) text.Append(" file=").Append(ResourceName(missing.FileName));
        if (timestamp is { } at)
        {
            text.Append(" stage=").Append(Stage)
                .Append(" at=").Append(at.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        }

        if (ResolveResponsibleMethod(current) is { } method)
        {
            var assemblyName = method.Module.Assembly.GetName().Name ?? "<unknown>";
            var declaring = method.DeclaringType?.FullName ?? "<global>";
            text.Append(" assembly=").Append(assemblyName)
                .Append(" site=").Append(declaring).Append('.').Append(method.Name);
        }

        text.Append(" origin=").Append(ClassifyOrigin(current))
            .Append(" message=").Append(SafeReason(current))
            .Append(" detail=").Append(SanitizeOriginalMessage(current.Message));
    }

    private static MethodBase? ResolveResponsibleMethod(Exception current) =>
        current.TargetSite ?? new StackTrace(current, fNeedFileInfo: false).GetFrame(0)?.GetMethod();

    private static string FormatStackTrace(Exception ex)
    {
        if (!string.IsNullOrWhiteSpace(ex.StackTrace))
            return Sanitize(ex.StackTrace);
        return Sanitize(new StackTrace(ex, fNeedFileInfo: false).ToString());
    }

    private static bool IsAssemblyDisplayName(string? candidate) =>
        candidate is not null && candidate.Contains(", Version=", StringComparison.Ordinal);

    private static bool IsSafeIdentifier(string value) =>
        value.Length is > 0 and <= 128 &&
        value.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_');

    private static string ResourceName(string? path)
    {
        if (path is null) return "<none>";
        if (IsAssemblyDisplayName(path))
        {
            var simpleName = path.Split(',', 2)[0].Trim();
            return IsSafeIdentifier(simpleName) ? simpleName : "<redacted>";
        }

        var name = Path.GetFileName(path);
        return IsSafeIdentifier(name) ? name : "<redacted>";
    }

    internal static string SanitizeOriginalMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return "<empty>";
        var normalized = WhitespaceRegex().Replace(Sanitize(message), " ").Trim();
        var withoutKeys = PemBlockRegex().Replace(normalized, "<redacted-key>");
        var withoutUserInfo = UrlUserInfoRegex().Replace(withoutKeys, "<redacted>@");
        var withoutSecrets = SecretTokenRegex().Replace(withoutUserInfo, "<redacted>");
        var withoutPaths = RootedPathRegex().Replace(withoutSecrets, static match =>
        {
            var leaf = Path.GetFileName(match.Value.TrimEnd('\\', '/'));
            return IsSafeIdentifier(leaf) ? $@"<path>\{leaf}" : "<path>";
        });
        return withoutPaths.Length <= MaxDetailLength ? withoutPaths : withoutPaths[..MaxDetailLength] + "...";
    }

    internal static string Sanitize(string text)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return profile.Length < 4 ? text : text.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
    }

    private static void TryAddFileListener(string path)
    {
        try
        {
            if (!Path.IsPathRooted(path)) return;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            Trace.Listeners.Add(new SanitizingListener(new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true }));
        }
        catch
        {
            // Optional file listener must never block startup.
        }
    }

    private static void AppendCrashLog(string sanitizedEntry)
    {
        if (Volatile.Read(ref s_crashDirectory) is not { Length: > 0 } directory) return;
        try
        {
            lock (s_fileLock)
            {
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, CrashLogFileName);
                var payload = Encoding.UTF8.GetBytes(sanitizedEntry + Environment.NewLine + "---" + Environment.NewLine);
                if (File.Exists(path) && new FileInfo(path).Length + payload.Length > MaxCrashLogBytes)
                {
                    var existing = File.ReadAllBytes(path);
                    var keep = Math.Min(existing.Length, MaxCrashLogBytes / 2);
                    using var truncated = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
                    truncated.Write(existing, existing.Length - keep, keep);
                }

                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                stream.Write(payload);
            }
        }
        catch
        {
            // Crash logging is strictly best-effort and must never mask the original failure.
        }
    }

    [GeneratedRegex(@"[\r\n\t]+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"-----BEGIN [^-]+-----(?:.*?-----END [^-]+-----)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PemBlockRegex();

    // No leading \b: access_token / client_secret must match too. "Authorization: Bearer <x>" redacts <x>, not only the scheme.
    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:token|secret|password|passwd|pwd|api[_-]?key|authorization|bearer|private[\s_-]*key)\b(?:\s*[:=]\s*(?:(?:bearer|basic)\s+)?\S+|\s+[A-Za-z0-9._~+/=-]{6,})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretTokenRegex();

    [GeneratedRegex(@"(?<=://)[^/\s@:]+:[^/\s@]+@", RegexOptions.CultureInvariant)]
    private static partial Regex UrlUserInfoRegex();

    [GeneratedRegex(@"(?:[A-Za-z]:\\|\\\\[^\\\s'""]+\\[^\\\s'""]+\\)[^'""\r\n:*?<>|\s]*", RegexOptions.CultureInvariant)]
    private static partial Regex RootedPathRegex();

    private sealed class SanitizingListener(TextWriter writer) : TextWriterTraceListener(writer)
    {
        public override void Write(string? message) => base.Write(message is null ? null : Sanitize(message));
        public override void WriteLine(string? message) => base.WriteLine(message is null ? null : Sanitize(message));
    }
}
