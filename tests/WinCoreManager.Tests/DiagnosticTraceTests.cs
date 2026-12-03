using System.ComponentModel;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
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
        Assert.Contains("origin=pathless-default", pathless, StringComparison.Ordinal);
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

    [Fact]
    public async Task Describe_records_stage_timestamp_component_and_preserves_async_stack_trace()
    {
        var previousStage = DiagnosticTrace.Stage;
        var stamp = new DateTimeOffset(2026, 12, 2, 23, 15, 0, TimeSpan.Zero);
        try
        {
            DiagnosticTrace.SetStage("startup.show");
            Exception? captured = null;
            try
            {
                await ThrowAsyncMissingFile();
            }
            catch (Exception ex)
            {
                captured = ex;
            }

            Exception? rethrown = null;
            try
            {
                ExceptionDispatchInfo.Capture(captured!).Throw();
            }
            catch (Exception ex)
            {
                rethrown = ex;
            }

            var output = DiagnosticTrace.Describe("dispatcher", rethrown!, stamp);

            Assert.Contains("stage=startup.show", output, StringComparison.Ordinal);
            Assert.Contains("at=2026-12-02T23:15:00.0000000+00:00", output, StringComparison.Ordinal);
            Assert.Contains("assembly=WinCoreManager.Tests", output, StringComparison.Ordinal);
            Assert.Contains(nameof(ThrowAsyncMissingFile), output, StringComparison.Ordinal);
        }
        finally
        {
            DiagnosticTrace.SetStage(previousStage);
        }
    }

    [Fact]
    public void Describe_distinguishes_assembly_bind_and_os_hresult_without_leaking_secrets_or_paths()
    {
        var assemblyBind = new FileNotFoundException(
            "Could not load file or assembly 'PresentationNative_cor3, Version=10.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089'.",
            "PresentationNative_cor3, Version=10.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
        var bindOutput = DiagnosticTrace.Describe("startup", assemblyBind);

        Assert.Contains("file=PresentationNative_cor3", bindOutput, StringComparison.Ordinal);
        Assert.Contains("origin=assembly-bind", bindOutput, StringComparison.Ordinal);
        Assert.Contains("Could not load file or assembly 'PresentationNative_cor3", bindOutput, StringComparison.Ordinal);

        var hrException = Marshal.GetExceptionForHR(unchecked((int)0x80070002))!;
        var hrOutput = DiagnosticTrace.Describe("dispatcher", hrException);
        Assert.Contains("origin=os-hresult", hrOutput, StringComparison.Ordinal);

        var secretBearing = new FileNotFoundException(
            @"Bearer eyJhbGciOiJIUzI1NiJ9 password=topsecret -----BEGIN PRIVATE KEY----- C:\SecretVault\CascadiaMono.ttf");
        var redactedOutput = DiagnosticTrace.Describe("dispatcher", secretBearing);
        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiJ9", redactedOutput, StringComparison.Ordinal);
        Assert.DoesNotContain("topsecret", redactedOutput, StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE KEY", redactedOutput, StringComparison.Ordinal);
        Assert.DoesNotContain(@"C:\SecretVault", redactedOutput, StringComparison.Ordinal);
        Assert.Contains("CascadiaMono.ttf", redactedOutput, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Authorization: Bearer abcDEF123456ghiJKL", "abcDEF123456ghiJKL")]
    [InlineData("Authorization: Basic dXNlcjpodW50ZXIy", "dXNlcjpodW50ZXIy")]
    [InlineData("GET https://deploy:hunter2pass@example.invalid/releases failed", "hunter2pass")]
    [InlineData("callback?access_token=gho_abcdef123456&x=1", "gho_abcdef123456")]
    [InlineData("client_secret=s3cr3tvalue", "s3cr3tvalue")]
    [InlineData("api-key: k3yvalue99", "k3yvalue99")]
    [InlineData("-----BEGIN RSA PRIVATE KEY----- MIIEow -----END RSA PRIVATE KEY-----", "MIIEow")]
    public void SanitizeOriginalMessage_redacts_credential_variants(string message, string secret)
    {
        var output = DiagnosticTrace.SanitizeOriginalMessage(message);

        Assert.DoesNotContain(secret, output, StringComparison.Ordinal);
    }

    [Fact]
    public void Unhandled_never_throws_when_the_exception_cannot_be_described()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "wincore-diag-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            DiagnosticTrace.ConfigureCrashDirectory(tempDir);

            DiagnosticTrace.Unhandled("dispatcher", new UndescribableException());

            var content = File.ReadAllText(Path.Combine(tempDir, DiagnosticTrace.CrashLogFileName));
            Assert.Contains("describe-failed=InvalidOperationException", content, StringComparison.Ordinal);
            Assert.Contains(typeof(UndescribableException).FullName!, content, StringComparison.Ordinal);
        }
        finally
        {
            DiagnosticTrace.ConfigureCrashDirectory(null);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Crash_log_stays_within_its_size_limit_and_keeps_the_newest_entry()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "wincore-diag-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            DiagnosticTrace.ConfigureCrashDirectory(tempDir);
            for (var i = 0; i < 200; i++)
                DiagnosticTrace.Unhandled("dispatcher", new FileNotFoundException(new string('x', 200), $"entry-{i}.ttf"));

            var path = Path.Combine(tempDir, DiagnosticTrace.CrashLogFileName);
            Assert.InRange(new FileInfo(path).Length, 1, DiagnosticTrace.MaxCrashLogBytes);
            Assert.Contains("file=entry-199.ttf", File.ReadAllText(path), StringComparison.Ordinal);
        }
        finally
        {
            DiagnosticTrace.ConfigureCrashDirectory(null);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class UndescribableException : Exception
    {
        public override string Message => throw new InvalidOperationException();
    }

    [Fact]
    public void Describe_expands_all_aggregate_exception_children()
    {
        var aggregate = new AggregateException(
            new FileNotFoundException(),
            new DirectoryNotFoundException());

        var output = DiagnosticTrace.Describe("task", aggregate);

        Assert.Contains("type=System.AggregateException", output, StringComparison.Ordinal);
        Assert.Contains("inner type=System.IO.FileNotFoundException", output, StringComparison.Ordinal);
        Assert.Contains("inner type=System.IO.DirectoryNotFoundException", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Unhandled_writes_bounded_sanitized_crash_log_when_crash_directory_is_configured()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "wincore-diag-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            DiagnosticTrace.ConfigureCrashDirectory(tempDir);
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            DiagnosticTrace.Unhandled("dispatcher", new FileNotFoundException(
                $"Missing '{profile}\\AppData\\Local\\probe.ttf' token=secret123",
                Path.Combine(profile, "AppData", "Local", "probe.ttf")));

            var logPath = Path.Combine(tempDir, DiagnosticTrace.CrashLogFileName);
            Assert.True(File.Exists(logPath));
            var content = File.ReadAllText(logPath);
            Assert.Contains("file=probe.ttf", content, StringComparison.Ordinal);
            Assert.DoesNotContain("secret123", content, StringComparison.Ordinal);
            if (profile.Length >= 4)
                Assert.DoesNotContain(profile, content, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DiagnosticTrace.ConfigureCrashDirectory(null);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void FirstChance_filter_targets_only_missing_file_and_loader_errors_and_enforces_cap()
    {
        Assert.True(DiagnosticTrace.IsTargetFirstChance(new FileNotFoundException()));
        Assert.True(DiagnosticTrace.IsTargetFirstChance(new DirectoryNotFoundException()));
        Assert.True(DiagnosticTrace.IsTargetFirstChance(new DllNotFoundException()));
        Assert.True(DiagnosticTrace.IsTargetFirstChance(new Win32Exception(2)));
        Assert.False(DiagnosticTrace.IsTargetFirstChance(new InvalidOperationException("ordinary")));
        Assert.False(DiagnosticTrace.IsTargetFirstChance(new OperationCanceledException()));

        var events = new List<string>();
        DiagnosticTrace.ResetFirstChanceCounterForTesting();
        for (var i = 0; i < DiagnosticTrace.MaxFirstChanceEvents + 10; i++)
        {
            if (DiagnosticTrace.TryFormatFirstChance(new FileNotFoundException("x", $"probe{i}.bin"), out var formatted))
                events.Add(formatted);
        }

        // Emits at most MaxFirstChanceEvents entries plus 1 cap-reached notice.
        Assert.Equal(DiagnosticTrace.MaxFirstChanceEvents + 1, events.Count);
        Assert.Contains("first-chance limit reached", events[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void FirstChance_dedupes_repeated_named_probes_and_keeps_a_separate_budget_for_pathless_errors()
    {
        DiagnosticTrace.ResetFirstChanceCounterForTesting();

        // Handled named probes (the same lock file checked on every start) are reported once.
        Assert.True(DiagnosticTrace.TryFormatFirstChance(new FileNotFoundException("x", "a.lock"), out _));
        Assert.False(DiagnosticTrace.TryFormatFirstChance(new FileNotFoundException("x", "a.lock"), out _));

        // Exhausting the named budget must not hide the DFC-02 signature (FileNotFoundException without a file name).
        for (var i = 0; i < DiagnosticTrace.MaxFirstChanceEvents + 5; i++)
            DiagnosticTrace.TryFormatFirstChance(new FileNotFoundException("x", $"noise{i}.bin"), out _);
        Assert.True(DiagnosticTrace.TryFormatFirstChance(new FileNotFoundException(), out var pathless));
        Assert.Contains("file=<none>", pathless, StringComparison.Ordinal);
        Assert.Contains("origin=pathless-default", pathless, StringComparison.Ordinal);

        var pathlessEvents = 1;
        for (var i = 0; i < DiagnosticTrace.MaxPathlessFirstChanceEvents + 5; i++)
            if (DiagnosticTrace.TryFormatFirstChance(new FileNotFoundException(), out _)) pathlessEvents++;
        Assert.Equal(DiagnosticTrace.MaxPathlessFirstChanceEvents + 1, pathlessEvents);
    }

    private static async Task ThrowAsyncMissingFile()
    {
        await Task.Yield();
        throw new FileNotFoundException();
    }
}
