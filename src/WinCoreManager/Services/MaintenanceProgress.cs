using System.Globalization;
using System.IO;
using System.Text;

namespace WinCoreManager.Services;

/// <summary>
/// Extrai o percentual reportado pela própria ferramenta de manutenção nas linhas de saída
/// (por exemplo "Verificação 25% concluída." / "Verification 25% complete."). Quando nenhuma
/// linha confiável chega, a interface permanece no indicador indeterminado — nunca há uma
/// porcentagem inventada.
/// </summary>
internal static class MaintenanceProgressParser
{
    /// <summary>Verifica se a linha anuncia o início do reparo em si (após a varredura).</summary>
    public static bool IsRepairActivity(string line) =>
        line.Contains("Beginning Verify and Repair Transaction", StringComparison.OrdinalIgnoreCase) ||
        line.Contains("[SR] Repairing corrupted file", StringComparison.OrdinalIgnoreCase);

    public static bool TryReadPercent(string line, out int percent)
    {
        percent = 0;
        var span = line.AsSpan();
        for (var index = span.IndexOf('%'); index >= 0; index = span.IndexOf('%'))
        {
            var end = index;
            var start = index;
            while (start > 0 && char.IsWhiteSpace(span[start - 1])) start--;
            var numberEnd = start;
            while (numberEnd > 0 && char.IsDigit(span[numberEnd - 1])) numberEnd--;
            if (numberEnd < start && start - numberEnd is >= 1 and <= 3 &&
                int.TryParse(span[numberEnd..start], CultureInfo.InvariantCulture, out var value) && value is >= 0 and <= 100)
            {
                percent = value;
                return true;
            }

            span = span[(end + 1)..];
        }

        return false;
    }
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
