using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace WinCoreManager.Helpers;

/// <summary>
/// ObservableCollection que publica uma população em lote como uma única notificação de redefinição.
/// Evita que listas extensas disparem uma atualização de interface por item adicionado.
/// </summary>
public sealed class BulkObservableCollection<T> : ObservableCollection<T>
{
    private bool _suppressed;
    private bool _changed;

    protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
    {
        if (_suppressed)
        {
            _changed = true;
            return;
        }

        base.OnCollectionChanged(e);
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        if (_suppressed)
        {
            _changed = true;
            return;
        }

        base.OnPropertyChanged(e);
    }

    /// <summary>Adiciona vários itens com uma única notificação.</summary>
    public void AddRange(IEnumerable<T> items)
    {
        var addition = items as IReadOnlyList<T> ?? items.ToArray();
        if (addition.Count == 0) return;
        using var scope = BeginUpdate();
        foreach (var item in addition) Add(item);
    }

    /// <summary>Substitui todo o conteúdo com uma única notificação.</summary>
    public void ReplaceAll(IEnumerable<T> items)
    {
        var replacement = items as IReadOnlyList<T> ?? items.ToArray();
        using var scope = BeginUpdate();
        Clear();
        foreach (var item in replacement) Add(item);
    }

    private IDisposable BeginUpdate()
    {
        _suppressed = true;
        return new UpdateScope(this);
    }

    private sealed class UpdateScope(BulkObservableCollection<T> owner) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            owner._suppressed = false;
            if (!owner._changed) return;
            owner._changed = false;
            owner.OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            owner.OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            owner.OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }
}
