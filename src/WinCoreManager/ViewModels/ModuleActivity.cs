using CommunityToolkit.Mvvm.ComponentModel;

namespace WinCoreManager.ViewModels;

/// <summary>Peça 3D que representa um módulo no cabeçalho e na sidebar.</summary>
public enum ModuleIcon { Cleanup, Uninstaller, Maintenance, Benchmark, Network, AppCenter, Disk, Gaming, FixMyPc }

/// <summary>Estado visível de um módulo. Só <see cref="Working"/> anima; os demais usam indicação estática ou um movimento curto.</summary>
public enum ModuleActivity
{
    /// <summary>Repouso: nenhuma operação em curso.</summary>
    Idle,
    /// <summary>Atividade real em curso. Anima quando o MotionGate permitir; caso contrário mostra indicação estática.</summary>
    Working,
    /// <summary>Espera por autorização ou revisão manual. Indicação estática, sem movimento.</summary>
    Waiting,
    /// <summary>Operação concluída: um movimento curto de retorno ao repouso.</summary>
    Completed,
    /// <summary>Operação encerrada sem conclusão, por cancelamento ou interrupção.</summary>
    Stopped,
}

/// <summary>
/// Estado de um módulo compartilhado pelo cabeçalho e pela sidebar. Não cria timers:
/// quem exibe o ícone apenas observa <see cref="Value"/>.
/// </summary>
public sealed class ModuleActivityTracker(ModuleIcon icon) : ObservableObject
{
    private ModuleActivity _value;

    public ModuleIcon Icon { get; } = icon;

    public ModuleActivity Value { get => _value; private set => SetProperty(ref _value, value); }

    public void Begin() => Value = ModuleActivity.Working;

    public void Wait() => Value = ModuleActivity.Waiting;

    /// <summary>Encerra a atividade. Um cancelamento solicitado não é conclusão: o chamador informa <paramref name="completed"/>.</summary>
    public void End(bool completed) => Value = completed ? ModuleActivity.Completed : ModuleActivity.Stopped;
}

/// <summary>
/// Converte a condição real de execução de um módulo em início e fim do rastreador. Um cancelamento pedido
/// não encerra a atividade: ela só termina quando a operação termina de fato.
/// </summary>
public sealed class ModuleActivityRun(ModuleIcon icon)
{
    private bool _running, _cancelRequested;

    public ModuleActivityTracker Tracker { get; } = new(icon);

    public void Sync(bool running)
    {
        if (running == _running) return;
        _running = running;
        if (running)
        {
            _cancelRequested = false;
            Tracker.Begin();
        }
        else Tracker.End(!_cancelRequested);
    }

    public void RequestCancel() => _cancelRequested = true;

    /// <summary>Marks the active run as ended without completion (failure, timeout, or declined prompt).</summary>
    public void MarkIncomplete() => _cancelRequested = true;
}

/// <summary>Módulo que informa a atividade real ao cabeçalho e à sidebar.</summary>
public interface IModuleActivitySource
{
    ModuleActivityTracker Activity { get; }
}
