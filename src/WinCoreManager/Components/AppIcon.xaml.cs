using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Components;

public partial class AppIcon : UserControl
{
    private static readonly DropShadowEffect LogoHalo = CreateLogoHalo();
    private static readonly Brush SupportPlate = CreateSupportPlate();
    private static SolidColorBrush CreateSupportPlate()
    {
        var brush = new SolidColorBrush(Color.FromRgb(0x1C, 0x2A, 0x3F));
        brush.Freeze();
        return brush;
    }
    public static readonly DependencyProperty ContrastHaloProperty = DependencyProperty.Register(nameof(ContrastHalo), typeof(bool), typeof(AppIcon), new PropertyMetadata(false, (d, _) => ((AppIcon)d).ShowCurrent()));
    public bool ContrastHalo { get => (bool)GetValue(ContrastHaloProperty); set => SetValue(ContrastHaloProperty, value); }

    private static DropShadowEffect CreateLogoHalo()
    {
        var effect = new DropShadowEffect { Color = Colors.White, BlurRadius = 7, ShadowDepth = 0, Opacity = 1 };
        effect.Freeze();
        return effect;
    }
    public static readonly DependencyProperty CatalogPresentationProperty = DependencyProperty.Register(nameof(CatalogPresentation), typeof(bool), typeof(AppIcon), new PropertyMetadata(false, (d, _) => ((AppIcon)d).ShowCurrent()));
    public bool CatalogPresentation { get => (bool)GetValue(CatalogPresentationProperty); set => SetValue(CatalogPresentationProperty, value); }

    public static readonly DependencyProperty AllowGenericFallbackProperty = DependencyProperty.Register(nameof(AllowGenericFallback), typeof(bool), typeof(AppIcon), new PropertyMetadata(true, (d, _) => ((AppIcon)d).ScheduleIconLoad()));
    public bool AllowGenericFallback { get => (bool)GetValue(AllowGenericFallbackProperty); set => SetValue(AllowGenericFallbackProperty, value); }

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(AppIcon), new PropertyMetadata(null, (d, _) => ((AppIcon)d).ScheduleIconLoad()));
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(ImageSource), typeof(AppIcon), new PropertyMetadata(null, (d, _) => ((AppIcon)d).ScheduleIconLoad()));
    public static readonly DependencyProperty FilePathProperty = Register(nameof(FilePath), typeof(string));
    public static readonly DependencyProperty FallbackFilePathProperty = Register(nameof(FallbackFilePath), typeof(string));
    public static readonly DependencyProperty UninstallerPathProperty = Register(nameof(UninstallerPath), typeof(string));
    public static readonly DependencyProperty PackageRootProperty = Register(nameof(PackageRoot), typeof(string));
    public static readonly DependencyProperty PackageApplicationIdProperty = Register(nameof(PackageApplicationId), typeof(string));
    public static readonly DependencyProperty PackageFamilyNameProperty = Register(nameof(PackageFamilyName), typeof(string));
    public static readonly DependencyProperty InstallLocationProperty = Register(nameof(InstallLocation), typeof(string));
    public static readonly DependencyProperty LauncherPathProperty = Register(nameof(LauncherPath), typeof(string));
    public static readonly DependencyProperty LauncherArgumentsProperty = Register(nameof(LauncherArguments), typeof(string));
    public static readonly DependencyProperty LoaderProperty = Register(nameof(Loader), typeof(Func<CancellationToken, Task<BitmapSource?>>));
    public static readonly DependencyProperty FallbackGeometryProperty = DependencyProperty.Register(nameof(FallbackGeometry), typeof(Geometry), typeof(AppIcon), new PropertyMetadata(null, (d, _) => ((AppIcon)d).ShowCurrent()));
    private CancellationTokenSource? _loading;
    private bool _loadQueued;

    public AppIcon()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ThemeResources.Changed -= OnThemeChanged;
            ThemeResources.Changed += OnThemeChanged;
            ScheduleIconLoad();
        };
        Unloaded += (_, _) =>
        {
            ThemeResources.Changed -= OnThemeChanged;
            _loading?.Cancel();
        };
        IsVisibleChanged += (_, _) => ScheduleIconLoad();
    }

    public string? Title { get => (string?)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public string? FilePath { get => (string?)GetValue(FilePathProperty); set => SetValue(FilePathProperty, value); }
    public string? FallbackFilePath { get => (string?)GetValue(FallbackFilePathProperty); set => SetValue(FallbackFilePathProperty, value); }
    public string? UninstallerPath { get => (string?)GetValue(UninstallerPathProperty); set => SetValue(UninstallerPathProperty, value); }
    public string? PackageRoot { get => (string?)GetValue(PackageRootProperty); set => SetValue(PackageRootProperty, value); }
    public string? PackageApplicationId { get => (string?)GetValue(PackageApplicationIdProperty); set => SetValue(PackageApplicationIdProperty, value); }
    public string? PackageFamilyName { get => (string?)GetValue(PackageFamilyNameProperty); set => SetValue(PackageFamilyNameProperty, value); }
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
        new PropertyMetadata(null, (d, _) => ((AppIcon)d).ScheduleIconLoad()));

    private void OnThemeChanged(AppTheme _)
    {
        if (IsLoaded && IsVisible && Source is null && (PackageRoot is { Length: > 0 } || Loader is not null))
            ScheduleIconLoad();
    }

    private void ShowCurrent() => Show(Source ?? Picture?.Source);

    private void ScheduleIconLoad()
    {
        _loading?.Cancel();
        Show(Source);
        if (Source is not null || !IsLoaded || !IsVisible || !HasAnyIconSource()) return;
        if (_loadQueued) return;
        _loadQueued = true;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(StartAsyncLoad));
    }

    private bool HasAnyIconSource() =>
        Loader is not null || FilePath is not null || FallbackFilePath is not null || UninstallerPath is not null ||
        PackageRoot is not null || LauncherPath is not null || InstallLocation is not null;

    private async void StartAsyncLoad()
    {
        _loadQueued = false;
        _loading?.Cancel();
        Show(Source);
        if (Source is not null || !IsLoaded || !IsVisible || !HasAnyIconSource()) return;
        using var request = new CancellationTokenSource();
        _loading = request;
        try
        {
            var image = await AppCenterIcons.ReadForDisplayAsync(Loader, FilePath, FallbackFilePath, UninstallerPath,
                LauncherPath, LauncherArguments, PackageRoot, PackageApplicationId, PackageFamilyName,
                InstallLocation, Title, AllowGenericFallback, request.Token);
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
        var iconExtent = double.IsNaN(Width) || Width <= 0 ? 40 : Width;
        // Frame Rust's artwork has a cream half that vanishes on light cards: it gets a dark support plate.
        var plate = source is BitmapImage { UriSource: { } art } && art.OriginalString.EndsWith("/AppLogos/framerust.png", StringComparison.Ordinal);
        var margin = plate ? 3 : bundled || CatalogPresentation ? 0 : iconExtent <= 28 ? 2 : iconExtent <= 36 ? 3 : 5;
        Picture.Margin = new Thickness(margin);
        Frame.BorderThickness = new Thickness(bundled || CatalogPresentation ? 0 : 1);
        CategoryIcon.Width = CategoryIcon.Height = CatalogPresentation ? 32 : iconExtent <= 28 ? 14 : 19;
        Monogram.FontSize = iconExtent <= 28 ? 10 : iconExtent <= 36 ? 12 : 14;
        if (plate) Frame.Background = SupportPlate;
        else if (bundled || CatalogPresentation) Frame.Background = Brushes.Transparent;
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
