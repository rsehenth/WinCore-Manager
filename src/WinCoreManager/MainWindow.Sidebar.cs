using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WinCoreManager.Helpers;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;

namespace WinCoreManager;

/// <summary>Menu lateral recolhível: só muda a largura da coluna e o estado de apresentação; páginas e ViewModels não são tocados.</summary>
public partial class MainWindow
{
    internal const double CollapsedSidebarWidth = 72;
    private static readonly TimeSpan SidebarTransition = TimeSpan.FromMilliseconds(140);

    // Uma GridLength não é animável: a coluna segue esta propriedade, que é.
    private static readonly DependencyProperty SidebarWidthProperty = DependencyProperty.Register(
        "SidebarWidth", typeof(double), typeof(MainWindow),
        new PropertyMetadata(248d, (d, e) => ((MainWindow)d).SidebarColumn.Width = new GridLength((double)e.NewValue)));

    private MotionGate? _sidebarMotion;
    private bool _sidebarAnimating;
    private int _sidebarTransition;

    private void InitializeSidebarMotion()
    {
        _sidebarMotion = new MotionGate(SidebarPanel, () =>
        {
            if (_sidebarAnimating && _sidebarMotion?.Allowed != true)
                ApplySidebarPreference(animate: false);
        });
    }

    private bool SidebarCollapsedPreference => DataContext is MainViewModel { IsSidebarCollapsed: true };

    private double SidebarTargetWidth(double windowWidth) => SidebarCollapsedPreference ? CollapsedSidebarWidth
        : windowWidth < 1000 ? 212 : windowWidth < 1440 ? 248 : 280;

    private void OnWindowSizeChangedForSidebar(Size size)
    {
        if (!_sidebarAnimating) SetValue(SidebarWidthProperty, SidebarTargetWidth(size.Width));
        SidebarArt.Visibility = size.Height < 940 || Sidebar.GetIsCollapsed(SidebarPanel) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Grows the first window until the whole menu fits, never beyond the work area of the monitor it opened on.</summary>
    private void FitInitialSize()
    {
        if (WindowState != WindowState.Normal || WindowPlacement.WorkArea(this) is not { } area) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var (width, height) = (area.Width / dpi.DpiScaleX, area.Height / dpi.DpiScaleY);
        MinWidth = Math.Min(MinWidth, width);
        MinHeight = Math.Min(MinHeight, height);
        Width = Math.Min(Width, width);
        Height = Math.Min(ActualHeight + Math.Ceiling(MainNavigationScroll.ScrollableHeight), height);
        WindowPlacement.CenterInWorkArea(this);
    }

    private void SetSidebarPresentation(bool collapsed)
    {
        Sidebar.SetIsCollapsed(SidebarPanel, collapsed);
        OnWindowSizeChangedForSidebar(new Size(ActualWidth > 0 ? ActualWidth : Width, ActualHeight));
        RepositionNotificationPopup();
    }

    /// <summary>Recolher esconde os nomes antes de estreitar; expandir só os mostra quando a largura chegou, evitando quebra de linha.</summary>
    private void ApplySidebarPreference(bool animate)
    {
        var collapsed = SidebarCollapsedPreference;
        var target = SidebarTargetWidth(ActualWidth > 0 ? ActualWidth : Width);
        var id = ++_sidebarTransition;
        var from = (double)GetValue(SidebarWidthProperty);
        if (collapsed) SetSidebarPresentation(true);
        if (!animate || _sidebarMotion?.Allowed != true || Math.Abs(from - target) < 0.5)
        {
            BeginAnimation(SidebarWidthProperty, null);
            _sidebarAnimating = false;
            SetValue(SidebarWidthProperty, target);
            SetSidebarPresentation(collapsed);
            return;
        }

        _sidebarAnimating = true;
        SetValue(SidebarWidthProperty, target);
        var animation = new DoubleAnimation(from, target, SidebarTransition)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        };
        // 30 quadros bastam para 140 ms e reduzem o relayout da página aberta.
        Timeline.SetDesiredFrameRate(animation, 30);
        animation.Completed += (_, _) =>
        {
            if (id != _sidebarTransition) return;
            _sidebarAnimating = false;
            SetValue(SidebarWidthProperty, SidebarTargetWidth(ActualWidth));
            SetSidebarPresentation(SidebarCollapsedPreference);
        };
        BeginAnimation(SidebarWidthProperty, animation);
    }
}
