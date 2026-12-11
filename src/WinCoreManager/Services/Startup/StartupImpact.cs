using System.Globalization;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace WinCoreManager.Services.Startup;

public enum StartupImpactLevel
{
    NotMeasured = 0,
    Low = 1,
    Medium = 2,
    High = 3,
}

public sealed record StartupImpactMeasurement(
    StartupImpactLevel Level,
    double AverageCpuMs,
    long AverageDiskBytes,
    int SampleCount);

public interface IStartupImpactReader
{
    IReadOnlyDictionary<string, StartupImpactMeasurement> Measure(
        IReadOnlyList<StartupEntry> entries, CancellationToken cancellationToken);
}

/// <summary>
/// Lê medições reais de inicialização registradas pelo Windows Diagnostics Infrastructure (WDI)
/// em %WINDIR%\System32\WDI\LogFiles\StartupInfo\&lt;SID&gt;_StartupInfo{1..5}.xml,
/// com classificação pelos limiares de CPU e disco documentados pela Microsoft.
/// </summary>
internal sealed class WindowsStartupImpactReader : IStartupImpactReader
{
    private const int MaxTraceFiles = 5;
    private const long MaxFileBytes = 4 * 1024 * 1024;

    // Critérios documentados pela Microsoft para o impacto de inicialização no Gerenciador de Tarefas:
    // Alto: > 1 s de CPU (1.000.000 us) ou > 3 MB de E/S de disco (3.000.000 bytes).
    // Médio: >= 300 ms de CPU (300.000 us) ou >= 300 KB (300.000 bytes) de E/S de disco, abaixo de Alto.
    // Baixo: medido abaixo dos limiares de Médio.
    internal const double HighCpuUs = 1_000_000.0;
    internal const double MediumCpuUs = 300_000.0;
    internal const long HighDiskBytes = 3_000_000L;
    internal const long MediumDiskBytes = 300_000L;

    // Executáveis compartilhados/hospedeiros genéricos nunca são associados apenas por caminho de imagem.
    private static readonly HashSet<string> SharedHostExecutables = new(StartupPaths.Indirect, StringComparer.OrdinalIgnoreCase)
    {
        "svchost.exe", "sihost.exe", "taskhostw.exe", "dllhost.exe", "mmc.exe",
        "runonce.exe", "javaw.exe", "java.exe", "dotnet.exe", "backgroundtaskhost.exe", "runtimebroker.exe",
    };

    private readonly string _directory;
    private readonly Func<string?> _currentUserSid;

    public WindowsStartupImpactReader()
        : this(Path.Combine(Environment.SystemDirectory, "WDI", "LogFiles", "StartupInfo"), CurrentUserSid)
    {
    }

    internal WindowsStartupImpactReader(string directory, Func<string?> currentUserSid)
    {
        _directory = directory;
        _currentUserSid = currentUserSid;
    }

    public IReadOnlyDictionary<string, StartupImpactMeasurement> Measure(
        IReadOnlyList<StartupEntry> entries, CancellationToken cancellationToken)
    {
        if (entries.Count == 0 || string.IsNullOrWhiteSpace(_directory))
            return new Dictionary<string, StartupImpactMeasurement>(StringComparer.Ordinal);

        var sid = _currentUserSid();
        if (!IsValidSid(sid))
            return new Dictionary<string, StartupImpactMeasurement>(StringComparer.Ordinal);

        var sessions = ReadSessions(_directory, sid!, cancellationToken);
        if (sessions.Count == 0)
            return new Dictionary<string, StartupImpactMeasurement>(StringComparer.Ordinal);

        return Associate(entries, sessions);
    }

    internal static StartupImpactLevel Classify(double averageCpuUs, long averageDiskBytes)
    {
        if (averageCpuUs > HighCpuUs || averageDiskBytes > HighDiskBytes)
            return StartupImpactLevel.High;
        if (averageCpuUs >= MediumCpuUs || averageDiskBytes >= MediumDiskBytes)
            return StartupImpactLevel.Medium;
        return StartupImpactLevel.Low;
    }

    private static IReadOnlyDictionary<string, StartupImpactMeasurement> Associate(
        IReadOnlyList<StartupEntry> entries, IReadOnlyList<IReadOnlyList<RootTrace>> sessions)
    {
        var enabled = entries.Where(entry => entry.Status == StartupStatus.Enabled).ToArray();
        if (enabled.Length == 0)
            return new Dictionary<string, StartupImpactMeasurement>(StringComparer.Ordinal);

        // Pré-normaliza caminhos diretos e raízes de pacotes Store entre entradas ativas para detectar ambiguidades.
        var directPathByEntry = new Dictionary<string, string>(StringComparer.Ordinal);
        var directPathCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var storeRootByEntry = new Dictionary<string, string>(StringComparer.Ordinal);
        var storeRootCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in enabled)
        {
            if (entry.Source == StartupSource.StoreTask)
            {
                if (TryNormalizeDirectory(entry.PackageIconRoot, out var packageRoot))
                {
                    storeRootByEntry[entry.Id] = packageRoot;
                    storeRootCounts[packageRoot] = storeRootCounts.GetValueOrDefault(packageRoot) + 1;
                }
            }
            else if (TryNormalizeExecutable(entry.FilePath, out var normalizedExe) && !IsSharedHost(normalizedExe))
            {
                directPathByEntry[entry.Id] = normalizedExe;
                directPathCounts[normalizedExe] = directPathCounts.GetValueOrDefault(normalizedExe) + 1;
            }
        }

        // Acumuladores por entrada: soma de médias por sessão de inicialização em que a entrada foi observada.
        var totals = new Dictionary<string, (double CpuUs, long DiskBytes, int Samples)>(StringComparer.Ordinal);

        foreach (var session in sessions)
        {
            if (session.Count == 0) continue;

            // Fase 1: associa entradas diretas (caminho completo exato, com desambiguação por argumentos se houver duplicata).
            var directClaims = new Dictionary<int, List<StartupEntry>>();
            var entryMatchedRoots = new Dictionary<string, List<int>>(StringComparer.Ordinal);

            foreach (var entry in enabled)
            {
                if (!directPathByEntry.TryGetValue(entry.Id, out var normalizedExe))
                    continue;

                var hasDuplicateExe = directPathCounts[normalizedExe] > 1;
                var expectedArgs = NormalizeArguments(entry.Arguments);

                for (var rootIndex = 0; rootIndex < session.Count; rootIndex++)
                {
                    var root = session[rootIndex];
                    if (!string.Equals(root.ExecutablePath, normalizedExe, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (hasDuplicateExe)
                    {
                        // Se duas entradas ativas apontam para o mesmo executável, exige correspondência exata de argumentos.
                        var traceArgs = NormalizeArguments(ExtractArguments(root.CommandLine));
                        if (!string.Equals(expectedArgs, traceArgs, StringComparison.OrdinalIgnoreCase))
                            continue;
                    }

                    if (!directClaims.TryGetValue(rootIndex, out var claimants))
                        directClaims[rootIndex] = claimants = [];
                    claimants.Add(entry);

                    if (!entryMatchedRoots.TryGetValue(entry.Id, out var matched))
                        entryMatchedRoots[entry.Id] = matched = [];
                    matched.Add(rootIndex);
                }
            }

            // Marca raízes reivindicadas por mais de uma entrada direta como ambíguas e descarta-as.
            var claimedRoots = new HashSet<int>();
            foreach (var (rootIndex, claimants) in directClaims)
            {
                claimedRoots.Add(rootIndex);
                if (claimants.Count > 1)
                {
                    foreach (var entry in claimants)
                        entryMatchedRoots.Remove(entry.Id);
                }
            }

            // Fase 2: associa tarefas Store com PackageIconRoot único a raízes ainda não reivindicadas dentro do pacote.
            var storeClaims = new Dictionary<int, List<StartupEntry>>();
            foreach (var entry in enabled)
            {
                if (entry.Source != StartupSource.StoreTask ||
                    !storeRootByEntry.TryGetValue(entry.Id, out var packageRoot) ||
                    storeRootCounts[packageRoot] != 1)
                    continue;

                for (var rootIndex = 0; rootIndex < session.Count; rootIndex++)
                {
                    if (claimedRoots.Contains(rootIndex)) continue;
                    var root = session[rootIndex];
                    if (IsSharedHost(root.ExecutablePath) || !StartupPaths.IsWithin(root.ExecutablePath, packageRoot))
                        continue;

                    if (!storeClaims.TryGetValue(rootIndex, out var claimants))
                        storeClaims[rootIndex] = claimants = [];
                    claimants.Add(entry);

                    if (!entryMatchedRoots.TryGetValue(entry.Id, out var matched))
                        entryMatchedRoots[entry.Id] = matched = [];
                    matched.Add(rootIndex);
                }
            }

            foreach (var (_, claimants) in storeClaims)
            {
                if (claimants.Count > 1)
                {
                    foreach (var entry in claimants)
                        entryMatchedRoots.Remove(entry.Id);
                }
            }

            // Acumula a sessão apenas para entradas com associação unívoca nesta inicialização.
            foreach (var (entryId, rootIndices) in entryMatchedRoots)
            {
                if (rootIndices.Count == 0) continue;
                long sessionCpuUs = 0;
                long sessionDiskBytes = 0;
                foreach (var rootIndex in rootIndices)
                {
                    var root = session[rootIndex];
                    sessionCpuUs = SaturatingAdd(sessionCpuUs, root.TotalCpuUs);
                    sessionDiskBytes = SaturatingAdd(sessionDiskBytes, root.TotalDiskBytes);
                }

                var current = totals.GetValueOrDefault(entryId);
                totals[entryId] = (
                    current.CpuUs + sessionCpuUs,
                    SaturatingAdd(current.DiskBytes, sessionDiskBytes),
                    current.Samples + 1);
            }
        }

        var result = new Dictionary<string, StartupImpactMeasurement>(totals.Count, StringComparer.Ordinal);
        foreach (var (entryId, (totalCpuUs, totalDiskBytes, samples)) in totals)
        {
            if (samples <= 0) continue;
            var avgCpuUs = totalCpuUs / samples;
            var avgDiskBytes = (long)Math.Round(totalDiskBytes / (double)samples, MidpointRounding.AwayFromZero);
            var level = Classify(avgCpuUs, avgDiskBytes);
            result[entryId] = new StartupImpactMeasurement(level, avgCpuUs / 1000.0, avgDiskBytes, samples);
        }

        return result;
    }

    private static List<IReadOnlyList<RootTrace>> ReadSessions(string directory, string sid, CancellationToken token)
    {
        var sessions = new List<IReadOnlyList<RootTrace>>(MaxTraceFiles);
        for (var index = 1; index <= MaxTraceFiles; index++)
        {
            token.ThrowIfCancellationRequested();
            // Abertura direta por nome exato (sem listar o diretório): funciona no modo padrão via bypass traverse + ACL do SID.
            var path = Path.Combine(directory, $"{sid}_StartupInfo{index}.xml");
            var roots = TryReadSessionFile(path, token);
            if (roots is { Count: > 0 })
                sessions.Add(roots);
        }
        return sessions;
    }

    private static List<RootTrace>? TryReadSessionFile(string path, CancellationToken token)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length is <= 0 or > MaxFileBytes)
                return null;

            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxFileBytes,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
            });

            var doc = XDocument.Load(reader);
            var root = doc.Root;
            if (root is null || !string.Equals(root.Name.LocalName, "StartupData", StringComparison.Ordinal))
                return null;

            return ParseProcessTrees(root, token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or XmlException or ArgumentException)
        {
            return null;
        }
    }

    private static List<RootTrace> ParseProcessTrees(XElement startupData, CancellationToken token)
    {
        var nodes = new List<ProcessNode>();
        foreach (var element in startupData.Elements("Process"))
        {
            token.ThrowIfCancellationRequested();
            var rawName = (string?)element.Attribute("Name");
            if (!TryNormalizeExecutable(rawName, out var normalizedExe))
                continue;

            var pidAttr = (string?)element.Attribute("PID");
            if (!int.TryParse(pidAttr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid) || pid <= 0)
                continue;

            var startTime = ((string?)element.Element("StartTime"))?.Trim() ?? "";
            var parentPidText = ((string?)element.Element("ParentPID"))?.Trim();
            _ = int.TryParse(parentPidText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parentPid);
            var parentStartTime = ((string?)element.Element("ParentStartTime"))?.Trim() ?? "";
            var commandLine = ((string?)element.Element("CommandLine"))?.Trim() ?? "";

            if (!TryReadCpuUs(element.Element("CpuUsage"), out var cpuUs) ||
                !TryReadDiskBytes(element.Element("DiskUsage"), out var diskBytes))
                continue;

            nodes.Add(new ProcessNode(normalizedExe, commandLine, pid, startTime, parentPid, parentStartTime, cpuUs, diskBytes));
        }

        if (nodes.Count == 0)
            return [];

        // Indexa processos por (PID, StartTime) para somar a árvore completa de processos filhos na inicialização.
        var keyToIndices = new Dictionary<(int Pid, string StartTime), List<int>>(nodes.Count);
        for (var i = 0; i < nodes.Count; i++)
        {
            var key = (nodes[i].Pid, nodes[i].StartTime);
            if (!keyToIndices.TryGetValue(key, out var list))
                keyToIndices[key] = list = [];
            list.Add(i);
        }

        var children = new List<int>[nodes.Count];
        var hasParentInTrace = new bool[nodes.Count];

        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node.ParentPid <= 0 || node.ParentStartTime.Length == 0)
                continue;
            if (!keyToIndices.TryGetValue((node.ParentPid, node.ParentStartTime), out var parents))
                continue;

            var parentIndex = parents[0];
            if (parentIndex == i) continue;
            hasParentInTrace[i] = true;
            children[parentIndex] ??= [];
            children[parentIndex].Add(i);
        }

        var roots = new List<RootTrace>();
        var visited = new HashSet<int>();
        var queue = new Queue<int>();

        for (var i = 0; i < nodes.Count; i++)
        {
            if (hasParentInTrace[i]) continue;

            visited.Clear();
            queue.Clear();
            visited.Add(i);
            queue.Enqueue(i);

            long totalCpuUs = 0;
            long totalDiskBytes = 0;

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                totalCpuUs = SaturatingAdd(totalCpuUs, nodes[current].CpuUs);
                totalDiskBytes = SaturatingAdd(totalDiskBytes, nodes[current].DiskBytes);

                if (children[current] is not { } childList) continue;
                foreach (var child in childList)
                {
                    if (visited.Add(child))
                        queue.Enqueue(child);
                }
            }

            var rootNode = nodes[i];
            roots.Add(new RootTrace(rootNode.ExecutablePath, rootNode.CommandLine, totalCpuUs, totalDiskBytes));
        }

        return roots;
    }

    private static bool TryReadCpuUs(XElement? element, out long cpuUs)
    {
        cpuUs = 0;
        if (element is null) return false;
        var units = ((string?)element.Attribute("Units"))?.Trim();
        if (!long.TryParse(element.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < 0)
            return false;

        if (string.Equals(units, "us", StringComparison.OrdinalIgnoreCase))
        {
            cpuUs = value;
            return true;
        }
        if (string.Equals(units, "ms", StringComparison.OrdinalIgnoreCase))
        {
            cpuUs = value > long.MaxValue / 1000 ? long.MaxValue : value * 1000;
            return true;
        }
        return false;
    }

    private static bool TryReadDiskBytes(XElement? element, out long diskBytes)
    {
        diskBytes = 0;
        if (element is null) return false;
        var units = ((string?)element.Attribute("Units"))?.Trim();
        if (!string.Equals(units, "bytes", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!long.TryParse(element.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < 0)
            return false;
        diskBytes = value;
        return true;
    }

    internal static bool IsSharedHost(string executablePath) =>
        SharedHostExecutables.Contains(Path.GetFileName(executablePath));

    private static bool TryNormalizeExecutable(string? path, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(path)) return false;
        var trimmed = path.Trim().Trim('"');
        if (trimmed.Length < 4 || !char.IsAsciiLetter(trimmed[0]) || trimmed[1] != ':' || trimmed[2] != '\\' ||
            trimmed.AsSpan(2).IndexOfAny(":/*?\"<>|") >= 0)
            return false;
        foreach (var ch in trimmed)
            if (char.IsControl(ch)) return false;

        try
        {
            var full = Path.GetFullPath(trimmed);
            if (!full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return false;
            normalized = full;
            return true;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex))
        {
            return false;
        }
    }

    private static bool TryNormalizeDirectory(string? path, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(path)) return false;
        var trimmed = path.Trim().Trim('"');
        if (trimmed.Length < 3 || !char.IsAsciiLetter(trimmed[0]) || trimmed[1] != ':' || trimmed[2] != '\\' ||
            trimmed.AsSpan(2).IndexOfAny(":/*?\"<>|") >= 0)
            return false;
        foreach (var ch in trimmed)
            if (char.IsControl(ch)) return false;

        try
        {
            normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(trimmed));
            return normalized.Length >= 3;
        }
        catch (Exception ex) when (StartupErrors.Expected(ex))
        {
            return false;
        }
    }

    internal static string ExtractArguments(string commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return "";
        var trimmed = commandLine.Trim();
        if (trimmed[0] == '"')
        {
            var end = trimmed.IndexOf('"', 1);
            return end > 0 && end + 1 < trimmed.Length ? trimmed[(end + 1)..].Trim() : "";
        }
        var exeIndex = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIndex >= 0)
        {
            var after = exeIndex + 4;
            if (after < trimmed.Length && char.IsWhiteSpace(trimmed[after]))
                return trimmed[after..].Trim();
            if (after == trimmed.Length)
                return "";
        }
        var space = trimmed.IndexOfAny([' ', '\t']);
        return space > 0 ? trimmed[(space + 1)..].Trim() : "";
    }

    private static string NormalizeArguments(string? arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments)) return "";
        var sb = new StringBuilder(arguments.Length);
        var inSpace = false;
        foreach (var ch in arguments.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!inSpace)
                {
                    sb.Append(' ');
                    inSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                inSpace = false;
            }
        }
        return sb.ToString();
    }

    private static bool IsValidSid(string? sid)
    {
        if (string.IsNullOrWhiteSpace(sid) || sid.Length > 184 || !sid.StartsWith("S-1-", StringComparison.Ordinal))
            return false;
        for (var i = 4; i < sid.Length; i++)
        {
            var ch = sid[i];
            if (!char.IsAsciiDigit(ch) && ch != '-') return false;
        }
        return sid[^1] != '-';
    }

    private static string? CurrentUserSid()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
            return identity.User?.Value;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    private static long SaturatingAdd(long left, long right) =>
        right > 0 && left > long.MaxValue - right ? long.MaxValue : left + right;

    private sealed record ProcessNode(
        string ExecutablePath,
        string CommandLine,
        int Pid,
        string StartTime,
        int ParentPid,
        string ParentStartTime,
        long CpuUs,
        long DiskBytes);

    private sealed record RootTrace(
        string ExecutablePath,
        string CommandLine,
        long TotalCpuUs,
        long TotalDiskBytes);
}
