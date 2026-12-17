using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

// LABORATORY ONLY. Drives the real Splash and SelfUpdateViewModel of the installed edition against a release served
// from memory: no request leaves the process, the GitHub client never reaches the network and every signature comes
// from a P-256 key generated for this run and discarded afterwards. The official trust chain and the shipped app are
// untouched; this harness is not part of any package.
//
// VisualHarness --update-lab --installer <setup.exe> --out <evidence folder>
//     [--uac dry-run|real] [--confirm-disposable-machine <COMPUTERNAME>] [--lang pt-BR|en-US|es-ES]
//     [--theme Light|Dark|FullBlack|FullWhite]
//     [--decision-timeout <seconds>] [--simulate-logon] [--auto-answer accept|decline (dry-run only)] [--tamper]
//
// dry-run (default) records the elevation request and answers it as a refused UAC; nothing is executed.
// real launches the verified installer through ShellExecute "runas": only in Windows Sandbox or on a machine whose
// name is confirmed with --confirm-disposable-machine. It refuses to start from an elevated process.
internal static partial class Program
{
    private const string LabRepository = "wincore-lab/update-fixture";
    private const long LabRepositoryId = 1;

    private static int RunUpdateLab()
    {
        if (!Args.TryGetValue("installer", out var installerPath) || !File.Exists(installerPath) ||
            !Args.TryGetValue("out", out var outDir) || string.IsNullOrWhiteSpace(outDir))
        {
            Console.Error.WriteLine("Usage: VisualHarness --update-lab --installer <setup.exe> --out <folder> [--uac dry-run|real]");
            return 2;
        }

        var theme = AppTheme.Light;
        if (Args.TryGetValue("theme", out var themeName) &&
            (!Enum.TryParse(themeName, ignoreCase: true, out theme) || !Enum.IsDefined(theme)))
        {
            Console.Error.WriteLine("--theme must be Light, Dark, FullBlack or FullWhite.");
            return 2;
        }

        var real = Args.TryGetValue("uac", out var uac) && uac == "real";
        if (Args.ContainsKey("uac") && uac is not ("real" or "dry-run"))
        {
            Console.Error.WriteLine("--uac must be dry-run or real.");
            return 2;
        }
        if (Environment.IsPrivilegedProcess)
        {
            Console.Error.WriteLine("Run the laboratory from a standard (non-elevated) session so the UAC request is real.");
            return 2;
        }
        if (real && Args.ContainsKey("auto-answer"))
        {
            Console.Error.WriteLine("--auto-answer exists only for dry-run: with real UAC a person must choose on the Splash.");
            return 2;
        }
        if (real && !IsDisposableMachine())
        {
            Console.Error.WriteLine("Real UAC runs only in Windows Sandbox or with --confirm-disposable-machine " +
                "<this computer name>, on a disposable machine. Never on a computer with a WinCore installation to keep.");
            return 2;
        }

        Directory.CreateDirectory(outDir);
        var log = new UpdateLabLog(Path.Combine(outDir, $"update-lab-{DateTime.Now:yyyyMMdd-HHmmss}.log"));
        var exit = 1;
        var thread = new Thread(() =>
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Startup += async (_, _) =>
            {
                try { exit = await RunUpdateLabAsync(installerPath, real, theme, log); }
                catch (Exception error)
                {
                    log.Write("ERROR " + error);
                    exit = 1;
                }
                finally { app.Shutdown(); }
            };
            app.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        log.Write($"EXIT {exit}");
        Console.WriteLine(log.Path);
        return exit;
    }

    private static bool IsDisposableMachine() =>
        string.Equals(Environment.UserName, "WDAGUtilityAccount", StringComparison.OrdinalIgnoreCase) ||
        Args.TryGetValue("confirm-disposable-machine", out var machine) &&
        string.Equals(machine, Environment.MachineName, StringComparison.OrdinalIgnoreCase);

    private static async Task<int> RunUpdateLabAsync(string installerPath, bool real, AppTheme theme, UpdateLabLog log)
    {
        if (Args.TryGetValue("lang", out var language)) LocalizationService.Current.Apply(language);
        var installed = GitHubReleases.InstalledVersion;
        var offered = $"{installed.Major}.{installed.Minor}.{installed.Patch + 1}-lab.1";
        var installer = await File.ReadAllBytesAsync(installerPath);
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var release = new LabRelease(signer, offered, installer, tamper: Args.ContainsKey("tamper"));

        var root = Path.Combine(Path.GetTempPath(), "WinCoreUpdateLab", Guid.NewGuid().ToString("N"));
        var appDirectory = Directory.CreateDirectory(Path.Combine(root, "installed")).FullName;
        File.WriteAllText(Path.Combine(appDirectory, SetupInstallation.Marker), "");
        var settings = new SettingsService(appDirectory, Path.Combine(root, "profile"));
        settings.Settings.CheckUpdatesOnStartup = true;
        settings.Settings.UpdateChannel = nameof(UpdateChannel.Prerelease);
        var staging = Path.Combine(settings.DataDirectory, "Updates");

        if (Args.ContainsKey("tamper")) log.Write("TAMPER the served installer differs by one byte from the signed one");
        log.Write("MODE " + (real ? "real UAC" : "dry-run (simulated UAC refusal, nothing executed)"));
        log.Write($"MACHINE {Environment.MachineName} user={Environment.UserName} elevated={Environment.IsPrivilegedProcess}");
        log.Write($"INSTALLED {installed} OFFERED {offered} language={LocalizationService.Current.CultureName} theme={theme}");
        log.Write($"INSTALLER {Path.GetFullPath(installerPath)} sha256={Convert.ToHexStringLower(SHA256.HashData(installer))}");
        log.Write($"LAB-KEY spki-sha256={Convert.ToHexStringLower(SHA256.HashData(signer.ExportSubjectPublicKeyInfo()))} (generated for this run, never saved)");
        log.Write($"LAB-PROFILE {root}");

        var previous = InstalledUpdate.StartProcess;
        if (!real)
        {
            InstalledUpdate.StartProcess = start =>
            {
                log.Write($"ELEVATION-REQUEST file={start.FileName} verb={start.Verb} shell={start.UseShellExecute} args={start.Arguments}");
                log.Write($"ELEVATION-REQUEST staged-sha256={Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(start.FileName)))}");
                throw new Win32Exception(1223);
            };
        }
        var handoff = false;
        var vm = new SelfUpdateViewModel(settings, release.Releases, installed, appDirectory,
            Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo()), session: new(elevated: false))
        {
            CanCloseApp = () => true,
            ConfirmUpdate = _ => throw new InvalidOperationException("The Panel dialog is not part of the startup flow."),
            CloseForUpdate = () =>
            {
                handoff = true;
                log.Write("HANDOFF the verified installer was started elevated; the app would close now");
                return Task.CompletedTask;
            },
        };

        using var cancel = new CancellationTokenSource();
        var timeout = Args.TryGetValue("decision-timeout", out var seconds) ? TimeSpan.FromSeconds(double.Parse(seconds,
            System.Globalization.CultureInfo.InvariantCulture)) : TimeSpan.FromSeconds(60);
        var host = SplashHost.Start(() => new SplashWindow(theme, LocalizationService.Current["Shell.Tagline"],
            installed.ToString(), LocalizationService.Current["Splash.Services"])
        {
            CancelStartupUpdate = () => cancel.Cancel(),
            UpdateDecisionTimeout = timeout,
        });
        string[] launchArgs = Args.ContainsKey("simulate-logon") ? [SingleInstanceChannel.WindowsStartupArgument] : [];
        log.Write($"LAUNCH args=[{string.Join(' ', launchArgs)}] asks-on-splash={App.AsksInstalledUpdateOnSplash(launchArgs)} decision-timeout={timeout.TotalSeconds}s");
        if (Args.TryGetValue("auto-answer", out var answer) && host.Window is { } splash)
            _ = AnswerWhenAskedAsync(splash, answer == "accept", log, cancel.Token);
        try
        {
            await vm.UpdateOnStartupAsync(status =>
            {
                log.Write($"PHASE {status.Phase} version={status.Version} cancel={status.CanCancel}" +
                    (status.Transfer is { } t ? $" bytes={t.Bytes}/{t.Total}" : ""));
                host.ReportUpdate(status);
            }, cancel.Token, App.AsksInstalledUpdateOnSplash(launchArgs) ? host.ConfirmInstalledUpdateAsync : null);
        }
        finally
        {
            InstalledUpdate.StartProcess = previous;
            host.Close();
            host.WaitForExit(TimeSpan.FromSeconds(5));
        }

        var leftovers = Directory.Exists(staging) ? Directory.GetFiles(staging) : [];
        log.Write($"RESULT state={vm.State} handoff={handoff} asset-requests={release.AssetRequests} banner={vm.ShowBanner}");
        log.Write($"STAGING {staging} files={leftovers.Length}" + (leftovers.Length > 0 ? " " + string.Join(", ", leftovers.Select(Path.GetFileName)) : ""));
        if (!handoff)
        {
            try { Directory.Delete(root, recursive: true); log.Write("CLEANUP lab profile removed"); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { log.Write("CLEANUP kept: " + error.Message); }
        }
        else log.Write("CLEANUP lab profile kept: the elevated installer may still read the staged copy");
        return 0;
    }

    private static async Task AnswerWhenAskedAsync(SplashWindow splash, bool accept, UpdateLabLog log, CancellationToken token)
    {
        try
        {
            while (!await splash.Dispatcher.InvokeAsync(() => splash.UpdateChoices.IsVisible, DispatcherPriority.Normal, token))
                await Task.Delay(100, token);
            await Task.Delay(1000, token);
            log.Write("AUTO-ANSWER " + (accept ? "Download and update" : "Not now") + " (dry-run)");
            await splash.Dispatcher.InvokeAsync(() => (accept ? splash.AcceptUpdate : splash.DeferUpdate)
                .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)));
        }
        catch (Exception error) when (error is OperationCanceledException or TaskCanceledException) { }
    }

    private sealed class UpdateLabLog(string path)
    {
        private readonly object _gate = new();
        public string Path { get; } = path;

        public void Write(string line)
        {
            var text = $"{DateTime.Now:yyyy-MM-ddTHH:mm:ss.fff} {line}";
            lock (_gate) File.AppendAllText(Path, text + Environment.NewLine, Encoding.UTF8);
            Console.WriteLine(text);
        }
    }

    // A GitHub-shaped release answered from memory; the same layout the unit-test fixture serves.
    private sealed class LabRelease : HttpMessageHandler
    {
        private readonly HttpClient _client;
        private readonly Dictionary<string, byte[]> _files = new();
        private readonly string _tag;
        private int _assetRequests;
        public int AssetRequests => Volatile.Read(ref _assetRequests);
        public GitHubReleases Releases { get; }

        public LabRelease(ECDsa signer, string version, byte[] installer, bool tamper)
        {
            _tag = "v" + version;
            var setup = $"WinCoreManager-{version}-win-x64-setup.exe";
            var portable = $"WinCoreManager-{version}-win-x64-portable.zip";
            var manifest = $"WinCoreManager-{version}-win-x64-distribution.txt";
            _files[setup] = installer;
            _files[portable] = "laboratory placeholder: the installed edition never downloads it"u8.ToArray();
            _files[manifest] = Encoding.ASCII.GetBytes(string.Join('\n', "wincore-distribution/1", "version=" + version,
                "commit=" + new string('0', 40), $"{Hash(_files[setup])}  {setup}", $"{Hash(_files[portable])}  {portable}",
                $"{new string('0', 64)}  WinCoreManager-{version}-source.zip", ""));
            foreach (var name in new[] { manifest, setup, portable })
                _files[name + ".sig"] = signer.SignData(_files[name], HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            // --tamper serves one altered byte after signing: the app must refuse it before any UAC request.
            if (tamper) _files[setup] = [.. installer[..^1], (byte)(installer[^1] ^ 0xFF)];
            _client = new HttpClient(this, disposeHandler: false);
            Releases = new GitHubReleases(_client, LabRepository, LabRepositoryId, TimeSpan.FromSeconds(10),
                TimeSpan.FromMinutes(5), publisherKey: Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo()));
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "github.com") Interlocked.Increment(ref _assetRequests);
            HttpContent content = uri.AbsolutePath switch
            {
                "/repos/" + LabRepository => new StringContent(JsonSerializer.Serialize(new
                {
                    id = LabRepositoryId, full_name = LabRepository, @private = false, disabled = false, archived = false,
                    html_url = "https://github.com/" + LabRepository
                })),
                "/repos/" + LabRepository + "/releases" => new StringContent(JsonSerializer.Serialize(new[]
                {
                    new
                    {
                        tag_name = _tag, draft = false, prerelease = true, published_at = DateTimeOffset.UtcNow.ToString("O"),
                        body = "Laboratory release served from memory.",
                        assets = _files.Select(kv => new
                        {
                            name = kv.Key, state = "uploaded", content_type = "application/octet-stream",
                            size = kv.Value.Length, digest = "sha256:" + Hash(kv.Value),
                            browser_download_url = $"https://github.com/{LabRepository}/releases/download/{_tag}/{kv.Key}"
                        })
                    }
                })),
                _ when _files.TryGetValue(Uri.UnescapeDataString(uri.Segments[^1]), out var bytes) =>
                    new StreamContent(new MemoryStream(bytes, writable: false)) { Headers = { ContentLength = bytes.Length } },
                _ => null!,
            };
            return Task.FromResult(content is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _client.Dispose();
            base.Dispose(disposing);
        }

        private static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
    }
}
