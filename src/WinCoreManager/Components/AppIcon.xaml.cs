using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Components;

public partial class AppIcon : UserControl
{
    private static readonly DropShadowEffect LogoHalo = CreateLogoHalo();
    public static readonly DependencyProperty ContrastHaloProperty = DependencyProperty.Register(nameof(ContrastHalo), typeof(bool), typeof(AppIcon), new PropertyMetadata(false, (d, _) => ((AppIcon)d).UpdateIcon()));
    public bool ContrastHalo { get => (bool)GetValue(ContrastHaloProperty); set => SetValue(ContrastHaloProperty, value); }

    private static DropShadowEffect CreateLogoHalo()
    {
        var effect = new DropShadowEffect { Color = Colors.White, BlurRadius = 7, ShadowDepth = 0, Opacity = 1 };
        effect.Freeze();
        return effect;
    }
    public static readonly DependencyProperty CatalogPresentationProperty = DependencyProperty.Register(nameof(CatalogPresentation), typeof(bool), typeof(AppIcon), new PropertyMetadata(false, (d, _) => ((AppIcon)d).UpdateIcon()));
    public bool CatalogPresentation { get => (bool)GetValue(CatalogPresentationProperty); set => SetValue(CatalogPresentationProperty, value); }

    public static readonly DependencyProperty TitleProperty = Register(nameof(Title), typeof(string));
    public static readonly DependencyProperty SourceProperty = Register(nameof(Source), typeof(ImageSource));
    public static readonly DependencyProperty FilePathProperty = Register(nameof(FilePath), typeof(string));
    public static readonly DependencyProperty FallbackFilePathProperty = Register(nameof(FallbackFilePath), typeof(string));
    public static readonly DependencyProperty UninstallerPathProperty = Register(nameof(UninstallerPath), typeof(string));
    public static readonly DependencyProperty PackageRootProperty = Register(nameof(PackageRoot), typeof(string));
    public static readonly DependencyProperty PackageApplicationIdProperty = Register(nameof(PackageApplicationId), typeof(string));
    public static readonly DependencyProperty InstallLocationProperty = Register(nameof(InstallLocation), typeof(string));
    public static readonly DependencyProperty LauncherPathProperty = Register(nameof(LauncherPath), typeof(string));
    public static readonly DependencyProperty LauncherArgumentsProperty = Register(nameof(LauncherArguments), typeof(string));
    public static readonly DependencyProperty LoaderProperty = Register(nameof(Loader), typeof(Func<CancellationToken, Task<BitmapSource?>>));
    public static readonly DependencyProperty FallbackGeometryProperty = Register(nameof(FallbackGeometry), typeof(Geometry));
    private CancellationTokenSource? _loading;

    public AppIcon()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateIcon();
        Unloaded += (_, _) => _loading?.Cancel();
        IsVisibleChanged += (_, _) => UpdateIcon();
    }

    public string? Title { get => (string?)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public string? FilePath { get => (string?)GetValue(FilePathProperty); set => SetValue(FilePathProperty, value); }
    public string? FallbackFilePath { get => (string?)GetValue(FallbackFilePathProperty); set => SetValue(FallbackFilePathProperty, value); }
    public string? UninstallerPath { get => (string?)GetValue(UninstallerPathProperty); set => SetValue(UninstallerPathProperty, value); }
    public string? PackageRoot { get => (string?)GetValue(PackageRootProperty); set => SetValue(PackageRootProperty, value); }
    public string? PackageApplicationId { get => (string?)GetValue(PackageApplicationIdProperty); set => SetValue(PackageApplicationIdProperty, value); }
    public string? InstallLocation { get => (string?)GetValue(InstallLocationProperty); set => SetValue(InstallLocationProperty, value); }
    public string? LauncherPath { get => (string?)GetValue(LauncherPathProperty); set => SetValue(LauncherPathProperty, value); }
    public string? LauncherArguments { get => (string?)GetValue(LauncherArgumentsProperty); set => SetValue(LauncherArgumentsProperty, value); }
    public Func<CancellationToken, Task<BitmapSource?>>? Loader
    {
        get => (Func<CancellationToken, Task<BitmapSource?>>?)GetValue(LoaderProperty);
        set => SetValue(LoaderProperty, value);
    }
    public Geometry? FallbackGeometry { get => (Geometry?)GetValue(FallbackGeometryProperty); set => SetValue(FallbackGeometryProperty, value); }

    private static DependencyProperty Register(string name, Type type) => DependencyProperty.Register(name, type, typeof(AppIcon),
        new PropertyMetadata(null, (d, _) => ((AppIcon)d).UpdateIcon()));

    private async void UpdateIcon()
    {
        _loading?.Cancel();
        Show(Source);
        if (Source is not null || !IsLoaded || !IsVisible) return;
        if (Loader is null && FilePath is null && FallbackFilePath is null && UninstallerPath is null &&
            PackageRoot is null && LauncherPath is null && InstallLocation is null) return;
        using var request = new CancellationTokenSource();
        _loading = request;
        try
        {
            var image = await AppCenterIcons.ReadForDisplayAsync(Loader, FilePath, FallbackFilePath, UninstallerPath,
                LauncherPath, LauncherArguments, PackageRoot, PackageApplicationId, InstallLocation, Title, request.Token);
            if (!request.IsCancellationRequested) Show(image);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (StartupErrors.Expected(ex) || ex is FormatException or NotSupportedException) { }
        finally { if (ReferenceEquals(_loading, request)) _loading = null; }
    }

    private void Show(ImageSource? source)
    {
        if (Picture is null || Monogram is null) return;
        Picture.Source = source;
        Picture.Effect = ContrastHalo && source is not null ? LogoHalo : null;
        // Arte própria já traz a sua placa: sem segunda moldura nem recuo, para não encolher em 26 px.
        var bundled = source is BitmapImage { UriSource: { } uri } && uri.OriginalString.Contains("/Assets/Icons/");
        Picture.Margin = new Thickness(bundled || CatalogPresentation ? 0 : 6);
        Frame.BorderThickness = new Thickness(bundled || CatalogPresentation ? 0 : 1);
        CategoryIcon.Width = CategoryIcon.Height = CatalogPresentation ? 32 : 19;
        if (bundled || CatalogPresentation) Frame.Background = Brushes.Transparent;
        else Frame.SetResourceReference(Border.BackgroundProperty, "SubtleBgBrush");
        CategoryIcon.Data = FallbackGeometry;
        CategoryIcon.Visibility = source is null && FallbackGeometry is not null ? Visibility.Visible : Visibility.Collapsed;
        Monogram.Text = source is null && FallbackGeometry is null ? Initials(Title) : "";
    }

    private static string Initials(string? title)
    {
        var words = (title ?? "").Split([' ', '.', '-', '_', '('], StringSplitOptions.RemoveEmptyEntries)
            .Where(word => char.IsLetterOrDigit(word[0])).Take(2);
        var text = string.Concat(words.Select(word => char.ToUpperInvariant(word[0])));
        return text.Length == 0 ? "?" : text;
    }
}
