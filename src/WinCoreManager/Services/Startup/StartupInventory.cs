using WinCoreManager.Localization;
using System.IO;

namespace WinCoreManager.Services.Startup;

public enum StartupSource { UserRun, MachineRun64, MachineRun32, UserFolder, CommonFolder, ScheduledTask, StoreTask }
public enum StartupStatus { Enabled, Disabled, Unknown }

public sealed record StartupEntry(
    string Id, string Name, string? Publisher, StartupSource Source, StartupStatus Status,
    string Location, string? FilePath, string? Arguments, string? Resolution, bool Recognized = false,
    string? Protection = null, string? Fingerprint = null, bool Stored = false, string? OriginalCommand = null)
{
    public string? DisplayName { get; init; }
    public string? PackageIconRoot { get; init; }

    /// <summary>Executável que o comando realmente dispara (launcher/atualizador). Usado apenas
    /// para localizar o aplicativo real por perto; o launcher nunca fornece o ícone.</summary>
    public string? IconLauncher { get; init; }

    /// <summary>Ícone declarado explicitamente por um atalho (.lnk), apenas para exibição.</summary>
    public string? IconLocation { get; init; }

    /// <summary>Indica que a alteração desta entrada exige elevação pontual (UAC) quando o app está em modo padrão.</summary>
    public bool RequiresElevation { get; init; }

    /// <summary>Nota técnica adicional exibida ao usuário antes e durante a revisão da entrada elegível.</summary>
    public string? ChangeNote { get; init; }

    /// <summary>Impacto real medido pelo Windows (WDI StartupInfo) em inicializações recentes do usuário atual.</summary>
    public StartupImpactMeasurement? Impact { get; init; }

    public bool CanChange => Source is StartupSource.UserFolder or StartupSource.CommonFolder or StartupSource.UserRun
        or StartupSource.MachineRun32 or StartupSource.MachineRun64 or StartupSource.ScheduledTask or StartupSource.StoreTask
        && Fingerprint is not null && Protection is null && Status != StartupStatus.Unknown;
}

public sealed record StartupInventoryResult(IReadOnlyList<StartupEntry> Entries, IReadOnlyList<string> Warnings)
{
    public static StartupInventoryResult Empty { get; } = new([], []);
}

/// <summary>Real work done by one inventory pass: finished phases (each source, then impact) out of the known total.</summary>
public readonly record struct StartupScanProgress(int Completed, int Total)
{
    /// <summary>Entries of the sources already read, while others are still running.</summary>
    public IReadOnlyList<StartupEntry>? Found { get; init; }
}

public interface IStartupInventory
{
    Task<StartupInventoryResult> LoadAsync(CancellationToken cancellationToken);

    /// <summary>Same read, reporting finished phases. Inventories that cannot report keep the indeterminate state.</summary>
    Task<StartupInventoryResult> LoadAsync(IProgress<StartupScanProgress> progress, CancellationToken cancellationToken) =>
        LoadAsync(cancellationToken);
}

internal interface IStartupSource
{
    string Label { get; }
    void Read(List<StartupEntry> entries, List<string> warnings, CancellationToken token);
}

internal sealed class StartupInventory(IEnumerable<IStartupSource> sources, IStartupImpactReader? impactReader = null) : IStartupInventory
{
    public Task<StartupInventoryResult> LoadAsync(CancellationToken cancellationToken) => LoadAsync(null, cancellationToken);

    public async Task<StartupInventoryResult> LoadAsync(IProgress<StartupScanProgress>? progress, CancellationToken cancellationToken)
    {
        var phases = sources.ToArray();
        var total = phases.Length + (impactReader is null ? 0 : 1);
        var read = new (List<StartupEntry> Entries, List<string> Warnings)[phases.Length];
        var gate = new object();
        var done = 0;
        progress?.Report(new(0, total));

        // Independent sources: the Store query alone waits seconds on PowerShell, so none holds back the others.
        await Task.WhenAll(phases.Select((source, index) => RunOnSta(() =>
        {
            List<StartupEntry> entries = [];
            List<string> warnings = [];
            try { source.Read(entries, warnings, cancellationToken); }
            catch (Exception ex) when (StartupErrors.Expected(ex))
            { warnings.Add(LocalizationService.Source("Message.0IncompleteScan", source.Label)); }
            cancellationToken.ThrowIfCancellationRequested();
            lock (gate)
            {
                read[index] = (entries, warnings);
                progress?.Report(new(++done, total) { Found = done < phases.Length && Compose() is { Length: > 0 } found ? found : null });
            }
            return 0;
        }, cancellationToken))).ConfigureAwait(false);

        return await Task.Run(() =>
        {
            var entries = Compose();
            if (impactReader is not null) progress?.Report(new(++done, total));
            return new StartupInventoryResult(entries, read.SelectMany(source => source.Warnings).Distinct().ToArray());
        }, cancellationToken).ConfigureAwait(false);

        // The entries of every source finished so far, in the order of the final list.
        StartupEntry[] Compose()
        {
            var entries = read.SelectMany(source => source.Entries ?? []).ToArray();
            if (impactReader is not null && entries.Length > 0)
            {
                try
                {
                    var measured = impactReader.Measure(entries, cancellationToken);
                    for (var i = 0; i < entries.Length; i++)
                        if (measured.TryGetValue(entries[i].Id, out var impact))
                            entries[i] = entries[i] with { Impact = impact };
                }
                catch (Exception ex) when (StartupErrors.Expected(ex))
                {
                    // Medição de impacto é complementar; indisponibilidade de logs WDI nunca invalida o inventário.
                }
            }
            return entries
                .OrderByDescending(entry => entry.Recognized)
                .ThenBy(entry => entry.Source == StartupSource.ScheduledTask)
                .ThenBy(entry => entry.DisplayName ?? entry.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
        }
    }

    internal static Task<T> RunOnSta<T>(Func<T> action, CancellationToken token)
    {
        if (token.IsCancellationRequested)
            return Task.FromCanceled<T>(token);

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                completion.SetResult(action());
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { completion.SetCanceled(token); }
            catch (Exception ex) { completion.SetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }
}

internal static class StartupErrors
{
    public static bool Expected(Exception ex) => ex is IOException or UnauthorizedAccessException
        or System.Security.SecurityException or System.Runtime.InteropServices.COMException
        or System.ComponentModel.Win32Exception or ArgumentException or System.Text.Json.JsonException
        or System.Xml.XmlException or System.Security.Cryptography.CryptographicException
        or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException;
}
