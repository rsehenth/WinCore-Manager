using CommunityToolkit.Mvvm.ComponentModel;

namespace WinCoreManager.ViewModels;

/// <summary>
/// Item da navegação lateral. O radio button da sidebar vincula IsSelected
/// em dois sentados; ao ser marcado, notifica o MainViewModel.
/// </summary>
public partial class NavItem : ObservableObject
{
    public override string ToString() => Localization.PresentationText.Translate(Title, Localization.LocalizationService.Current.Culture);

    private readonly Action<NavItem> _onSelected;

    public NavItem(string title, string glyph, ViewModelBase viewModel, bool isSelected, Action<NavItem> onSelected)
    {
        Title = title;
        Glyph = glyph;
        ViewModel = viewModel;
        _onSelected = onSelected;

        _isSelected = isSelected;
    }

    public string Title { get; }

    /// <summary>Chave da geometria em Themes/Icons.xaml.</summary>
    public string Glyph { get; }

    public ViewModelBase ViewModel { get; }

    public bool IsUpdates => ViewModel is UpdatesViewModel;

    public object GlyphContent => IsUpdates ? ViewModel : ViewModel is IModuleActivitySource source ? source.Activity : Glyph;

    public UpdatesIconActivity UpdateActivity => ViewModel is UpdatesViewModel updates
        ? updates.IconActivity : UpdatesIconActivity.Idle;

    internal void RefreshUpdateActivity() => OnPropertyChanged(nameof(UpdateActivity));

    [ObservableProperty]
    private bool _isSelected;

    partial void OnIsSelectedChanged(bool value)
    {
        if (value)
        {
            _onSelected(this);
        }
    }
}
