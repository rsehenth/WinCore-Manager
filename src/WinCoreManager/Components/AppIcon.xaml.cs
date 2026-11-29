using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Components;

public partial class AppIcon : UserControl
{
    public static readonly DependencyProperty TitleProperty = Register(nameof(Title), typeof(string));
    public static readonly DependencyProperty SourceProperty = Register(nameof(Source), typeof(ImageSource));
    public static readonly DependencyProperty FilePathProperty = Register(nameof(FilePath), typeof(string));
    public static readonly DependencyProperty PackageRootProperty = Register(nameof(PackageRoot), typeof(string));
    public static readonly DependencyProperty LoaderProperty = Register(nameof(Loader), typeof(Func<CancellationToken, Task<BitmapSource?>>));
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
    public string? PackageRoot { get => (string?)GetValue(PackageRootProperty); set => SetValue(PackageRootProperty, value); }
    public Func<CancellationToken, Task<BitmapSource?>>? Loader
    {
        get => (Func<CancellationToken, Task<BitmapSource?>>?)GetValue(LoaderProperty);
        set => SetValue(LoaderProperty, value);
    }

    private static DependencyProperty Register(string name, Type type) => DependencyProperty.Register(name, type, typeof(AppIcon),
        new PropertyMetadata(null, (d, _) => ((AppIcon)d).UpdateIcon()));

    private async void UpdateIcon()
    {
        _loading?.Cancel();
        Show(Source);
        if (Source is not null || !IsLoaded || !IsVisible) return;
        var loader = Loader;
        if (loader is null && PackageRoot is { Length: > 0 } location)
            loader = token => PackagedProgramIcon.ReadAsync(location, token);
        if (loader is null && FilePath is { Length: > 0 } file)
            loader = token => RegisteredProgramIcon.ReadAsync(file, token);
        if (loader is null) return;
        using var request = new CancellationTokenSource();
        _loading = request;
        try
        {
            var image = await loader(request.Token);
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
        Monogram.Text = source is null ? Initials(Title) : "";
    }

    private static string Initials(string? title)
    {
        var words = (title ?? "").Split([' ', '.', '-', '_', '('], StringSplitOptions.RemoveEmptyEntries)
            .Where(word => char.IsLetterOrDigit(word[0])).Take(2);
        var text = string.Concat(words.Select(word => char.ToUpperInvariant(word[0])));
        return text.Length == 0 ? "?" : text;
    }
}
