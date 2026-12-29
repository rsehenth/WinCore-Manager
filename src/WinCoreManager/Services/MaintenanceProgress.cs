using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace WinCoreManager.Services;

/// <summary>
/// Extrai o percentual, fase e ETA reportados pela própria ferramenta de manutenção nas
/// linhas de saída (SFC, DISM e CHKDSK). Quando nenhuma linha confiável chega, a interface
/// permanece no indicador indeterminado — nunca há uma porcentagem inventada.
/// </summary>
internal static partial class MaintenanceProgressParser
{
    private static readonly NumberFormatInfo DecimalComma = new() { NumberDecimalSeparator = "," };

    /// <summary>Verifica se a linha anuncia o início do reparo em si (após a varredura).</summary>
    public static bool IsRepairActivity(string line) =>
        line.Contains("Beginning Verify and Repair Transaction", StringComparison.OrdinalIgnoreCase) ||
        line.Contains("[SR] Repairing corrupted file", StringComparison.OrdinalIgnoreCase);

    public static bool TryReadPercent(string line, out int percent)
    {
        if (TryReadExactPercent(line, out var exact))
        {
            percent = (int)Math.Floor(exact);
            return true;
        }
        percent = 0;
        return false;
    }

    public static bool TryReadExactPercent(string line, out double percent)
    {
        percent = 0;
        if (string.IsNullOrWhiteSpace(line)) return false;

        // CHKDSK inclui Estágio e Total na mesma linha; o progresso da operação acompanha Total.
        if (TryParseMatch(TotalPercentRegex().Match(line), out percent)) return true;

        foreach (Match match in PercentValueRegex().Matches(line))
        {
            if (TryParseMatch(match, out percent)) return true;
        }

        foreach (Match match in LocalizedPercentRegex().Matches(line))
        {
            if (TryParseMatch(match, out percent)) return true;
        }

        return false;
    }

    public static bool TryReadEtaSeconds(string line, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(line)) return false;
        var match = EtaRegex().Match(line);
        if (!match.Success) return false;
        if (!int.TryParse(match.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var hours) ||
            !int.TryParse(match.Groups[2].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) ||
            !int.TryParse(match.Groups[3].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var secs) ||
            minutes >= 60 || secs >= 60)
        {
            return false;
        }

        var total = hours * 3600d + minutes * 60d + secs;
        if (total <= 0 || total > 86400 * 7) return false;
        seconds = total;
        return true;
    }

    public static string? TryReadPhaseKey(string toolKey, string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        if (toolKey.StartsWith("sfc_", StringComparison.Ordinal))
        {
            if (line.Contains("Beginning system scan", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Iniciando verificação de arquivos", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Iniciando comprobación de archivos", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Iniciando la comprobación del sistema", StringComparison.OrdinalIgnoreCase))
                return "Maintenance.Phase.SfcScan";
            if (line.Contains("Beginning verification phase", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Iniciando fase de verificação", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Iniciando la fase de comprobación", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Iniciando fase de comprobación", StringComparison.OrdinalIgnoreCase))
                return "Maintenance.Phase.SfcVerifying";
        }
        else if (toolKey.StartsWith("dism_", StringComparison.Ordinal))
        {
            if (line.Contains("Image Version", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Versão da Imagem", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Versión de la imagen", StringComparison.OrdinalIgnoreCase))
            {
                return toolKey switch
                {
                    "dism_checkhealth" => "Maintenance.Phase.DismCheck",
                    "dism_scanhealth" => "Maintenance.Phase.DismScan",
                    "dism_analyzecomponentstore" => "Maintenance.Phase.DismAnalyzeStore",
                    "dism_restorehealth" or "dism_restorehealth_local" => "Maintenance.Phase.DismRestore",
                    "dism_startcomponentcleanup" => "Maintenance.Phase.DismCleanup",
                    _ => null,
                };
            }
        }
        return null;
    }

    public static bool TryReadStageLine(string line, out string stageText)
    {
        stageText = string.Empty;
        if (string.IsNullOrWhiteSpace(line)) return false;
        var trimmed = line.Trim();
        if (ChkdskStageHeaderRegex().IsMatch(trimmed))
        {
            stageText = trimmed;
            return true;
        }
        return false;
    }

    /// <summary>
    /// Identifica quadros puramente transitórios de barra/progresso (como `[== 12.5% ==]` do DISM ou
    /// repetições intermediárias abaixo de 100%) para atualizar a UI sem inundar Registro ou buffers.
    /// Mensagens de erro, início de etapa ou texto diagnóstico combinado (ex.: `100.0% No corruption...`)
    /// nunca são descartadas.
    /// </summary>
    public static bool IsTransientProgressLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return true;
        var trimmed = line.Trim();
        if (PureDismBarRegex().IsMatch(trimmed)) return true;
        if (ChkdskProgressTickRegex().IsMatch(trimmed) && TryReadExactPercent(trimmed, out var pct) && pct < 100) return true;
        if (SfcProgressTickRegex().IsMatch(trimmed) && TryReadExactPercent(trimmed, out var sfcPct) && sfcPct < 100) return true;
        return false;
    }

    private static bool TryParseMatch(Match match, out double percent)
    {
        percent = 0;
        if (!match.Success) return false;
        var span = match.Groups[1].ValueSpan;
        return double.TryParse(span, NumberStyles.AllowDecimalPoint,
                   span.Contains(',') ? DecimalComma : CultureInfo.InvariantCulture, out var value)
               && value is >= 0 and <= 100
               && Assign(out percent, value);
    }

    private static bool Assign(out double target, double value)
    {
        target = value;
        return true;
    }

    [GeneratedRegex(@"\bTotal\s*:\s*([0-9]{1,3}(?:[.,][0-9]{1,2})?)\s*%", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex TotalPercentRegex();

    [GeneratedRegex(@"\b([0-9]{1,3}(?:[.,][0-9]{1,2})?)\s*%(?![0-9A-Za-z])", RegexOptions.CultureInvariant)]
    private static partial Regex PercentValueRegex();

    [GeneratedRegex(@"\b([0-9]{1,3}(?:[.,][0-9]{1,2})?)\s+(?:por\s+cento|percent)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex LocalizedPercentRegex();

    [GeneratedRegex(@"\bETA\s*:\s*([0-9]{1,3}):([0-9]{2}):([0-9]{2})\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex EtaRegex();

    [GeneratedRegex(@"^(?:Stage|Estágio|Etapa)\s+[0-9]+\s*:", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ChkdskStageHeaderRegex();

    [GeneratedRegex(@"^\[[=\s]*[0-9]{1,3}(?:[.,][0-9]{1,2})?\s*%[=\s]*\]$", RegexOptions.CultureInvariant)]
    private static partial Regex PureDismBarRegex();

    [GeneratedRegex(@"^(?:Progresso|Progress|Progreso)\s*:.*?(?:Total\s*:|Estágio\s*:|Etapa\s*:|Stage\s*:)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ChkdskProgressTickRegex();

    [GeneratedRegex(@"^(?:Verificação|Verification|Verificación)\s+[0-9]{1,3}\s*%\s+(?:concluída|complete|completada)\.?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SfcProgressTickRegex();
}

/// <summary>
/// Acompanha a atividade real de varredura/reparo do SFC no CBS.log. Somente linhas [SR]
/// com carimbo de data/hora posterior ao início desta execução são emitidas: linhas antigas
/// ou de outras execuções nunca são apresentadas como progresso. A leitura falha em
/// silêncio quando o processo atual não tem permissão — o progresso honesto então é o
/// indicador indeterminado, não um percentual falso.
/// </summary>
internal sealed class CbsProgressMonitor : IDisposable
{
    internal const string DefaultLogPath = @"C:\Windows\Logs\CBS\CBS.log";

    private readonly string _path;
    private readonly DateTime _startedLocal;
    private readonly Action<CbsActivity> _onActivity;
    private readonly Timer _timer;
    private readonly object _gate = new();
    private long _offset = -1; // -1: a primeira leitura parte do fim do arquivo.
    private bool _failed;
    private int _polling;
    private int _repaired;
    private int _unrepaired;
    private byte[] _pending = [];

    public CbsProgressMonitor(Action<CbsActivity> onActivity, DateTime startedLocal, string? path = null, bool autoStart = true)
    {
        _path = string.IsNullOrWhiteSpace(path) ? DefaultLogPath : path!;
        _startedLocal = startedLocal;
        _onActivity = onActivity;
        // Linha de base síncrona: o que já existe no log neste instante pertence a execuções
        // anteriores; a partir daqui, só linhas novas (e com carimbo desta execução) são emitidas.
        PollTick(null);
        _timer = new Timer(PollTick, null, autoStart ? TimeSpan.Zero : Timeout.InfiniteTimeSpan,
            autoStart ? TimeSpan.FromSeconds(2) : Timeout.InfiniteTimeSpan);
    }

    internal readonly record struct CbsActivity(string Line, bool RepairStarted);

    /// <summary>(Reparos relatados, itens não reparados, alguma atividade desta execução foi vista.)</summary>
    internal (int Repaired, int Unrepaired, bool Any) Summary
    {
        get { lock (_gate) return (_repaired, _unrepaired, _offset >= 0 && !_failed); }
    }

    public void Dispose() => _timer.Dispose();

    /// <summary>Sonda manual (testes): lê novas linhas elegíveis e emite as atividades desta execução.</summary>
    internal void PollForTesting() => PollTick(null);

    private void PollTick(object? state)
    {
        if (Interlocked.Exchange(ref _polling, 1) != 0) return;
        try
        {
            Poll();
        }
        finally
        {
            Interlocked.Exchange(ref _polling, 0);
        }
    }

    private void Poll()
    {
        List<CbsActivity>? activities = null;
        try
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            lock (_gate)
            {
                if (_offset < 0) _offset = stream.Length; // Só o que for escrito a partir de agora.
                if (stream.Length < _offset) { _offset = 0; _pending = []; } // Log truncado/rotacionado.
                if (stream.Length == _offset) return;

                stream.Seek(_offset, SeekOrigin.Begin);
                var available = (int)Math.Min(stream.Length - _offset, 256 * 1024);
                var buffer = new byte[available];
                var read = 0;
                while (read < available)
                {
                    var chunk = stream.Read(buffer, read, available - read);
                    if (chunk <= 0) break;
                    read += chunk;
                }

                var combined = new byte[_pending.Length + read];
                _pending.CopyTo(combined, 0);
                buffer.AsSpan(0, read).CopyTo(combined.AsSpan(_pending.Length));

                var consumed = 0;
                var start = 0;
                activities = [];
                for (var index = 0; index < combined.Length; index++)
                {
                    if (combined[index] != (byte)'\n') continue;
                    var line = Decode(combined, start, index);
                    start = index + 1;
                    consumed = start;
                    if (line.Length == 0) continue;
                    if (!IsCurrentRunEntry(line, _startedLocal)) continue;
                    var repair = line.Contains("[SR] Repairing corrupted file", StringComparison.Ordinal);
                    if (repair) _repaired++;
                    else if (line.Contains("[SR] Cannot repair", StringComparison.Ordinal)) _unrepaired++;
                    activities.Add(new CbsActivity(line, repair ||
                        MaintenanceProgressParser.IsRepairActivity(line)));
                }

                _offset += consumed;
                _pending = combined[consumed..];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sem permissão (ou log indisponível): nenhuma evidência inventada — para de consultar.
            lock (_gate) _failed = true;
        }

        if (activities is not null)
        {
            foreach (var activity in activities)
            {
                _onActivity(activity);
            }
        }
    }

    private static string Decode(byte[] buffer, int start, int end) =>
        Encoding.UTF8.GetString(buffer, start, end - start).TrimEnd('\r').Trim();

    /// <summary>Aceita somente linhas de service stack com carimbo posterior ao início da execução atual.</summary>
    internal static bool IsCurrentRunEntry(string line, DateTime startedLocal)
    {
        if (!line.Contains("[SR]", StringComparison.Ordinal)) return false;
        // Formato do CBS.log: 2026-12-01 14:48:30,123 Info CSI ... [SR] ...
        if (!DateTime.TryParseExact(line.AsSpan(0, Math.Min(23, line.Length)), "yyyy-MM-dd HH:mm:ss,fff",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamp)) return false;
        return stamp >= startedLocal.AddSeconds(-2);
    }
}
