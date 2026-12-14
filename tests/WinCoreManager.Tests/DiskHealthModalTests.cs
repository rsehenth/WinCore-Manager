using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>Stable 1.0.0, Etapa 03: Saúde dos Discos como modal de Sensores, sobre a infraestrutura de Manutenção.</summary>
public sealed class DiskHealthModalTests
{
    internal static (DiskHealthViewModel Model, Func<int> Reads) Model(Func<CancellationToken, DiskHealthReport>? read = null)
    {
        var reads = 0;
        var service = new DiskHealthService(token =>
        {
            Interlocked.Increment(ref reads);
            return read is null ? Rc3FunctionalTests.TestDisks() : read(token);
        }, TimeProvider.System);
        return (new DiskHealthViewModel(service), () => Volatile.Read(ref reads));
    }

    private static Window HiddenOwner()
    {
        var owner = new Window { Width = 900, Height = 600 };
        PostRc22Etapa1.Hide(owner);
        owner.Show();
        return owner;
    }

    /// <summary>Abre o modal de verdade (ShowDialog) e, de dentro do laço aninhado, inspeciona e fecha a janela.</summary>
    private static void OpenAndInspect(Window owner, DiskHealthViewModel model, Func<DiskHealthWindow, Task> inspect,
        IInputElement? opener = null, int settleMilliseconds = 400)
    {
        Exception? failure = null;
        _ = owner.Dispatcher.InvokeAsync(async () =>
        {
            await Task.Delay(settleMilliseconds);
            var dialog = Application.Current.Windows.OfType<DiskHealthWindow>().Single();
            try { await inspect(dialog); }
            catch (Exception ex) { failure = ex; }
            finally { if (dialog.IsVisible) dialog.Close(); }
        }, DispatcherPriority.Background);
        DiskHealthWindow.Open(owner, model, opener);
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static DiskHealthCard CardOf(DiskHealthWindow dialog) => Assert.IsType<DiskHealthCard>(dialog.FindName("Disks"));

    [Fact]
    public Task Modal_shows_every_disk_through_the_shared_model_and_never_calls_unknown_healthy() => WpfTestThread.Run(async () =>
    {
        var (model, reads) = Model();
        var owner = HiddenOwner();
        try
        {
            OpenAndInspect(owner, model, dialog =>
            {
                var card = CardOf(dialog);
                // Mesmo modelo (e, portanto, mesmo cache de leitura) que Manutenção usa; nenhuma segunda leitura.
                Assert.Same(model, card.DataContext);
                Assert.Same(model, dialog.DataContext);
                Assert.True(card.Detailed);
                Assert.False(card.ShowHeader);
                Assert.Equal(Visibility.Collapsed, Assert.IsType<Grid>(card.FindName("HeaderGrid")).Visibility);
                Assert.Equal(1, reads());

                var list = Assert.IsType<ItemsControl>(card.FindName("DiskList"));
                Assert.Equal(2, list.Items.Count);
                Assert.Equal(["Fixture NVMe", "Fixture SATA SSD"], model.Disks.Select(disk => disk.Model));

                var healthy = DiskHealthRow.StateLabel(DiskHealthState.Healthy);
                // Só o disco com leitura é "Saudável"; o sem leitura aparece como "Sem dados", nunca como saudável.
                Assert.Equal(1, Visuals<TextBlock>(list).Count(text => text.IsVisible && text.Text == healthy));
                var unknown = model.Disks.Single(disk => disk.HealthState == DiskHealthState.Unknown);
                Assert.Equal("Sem dados", unknown.BadgeText);
                Assert.Contains(Visuals<TextBlock>(list), text => text.IsVisible && text.Text == "Sem dados");
                // Dado ausente: nota explicando, sem barra de vida e sem percentual inventado.
                Assert.True(unknown.HasNote);
                Assert.False(unknown.HasRemaining);
                Assert.Equal(model.Disks.Count(disk => disk.HasRemaining), Visuals<ProgressBar>(list).Count(bar => bar.IsVisible));
                return Task.CompletedTask;
            });
            Assert.Equal(1, reads());
        }
        finally { owner.Close(); }
    });

    [Fact]
    public Task Modal_header_matches_the_requested_texts_in_both_languages() => WpfTestThread.Run(async () =>
    {
        var (model, _) = Model();
        var owner = HiddenOwner();
        try
        {
            foreach (var (language, title, subtitle) in new[]
            {
                (LocalizationService.Portuguese, "Saúde dos Discos", "Diagnóstico e informações SMART"),
                (LocalizationService.English, "Disk Health", "Diagnostics and SMART information"),
            })
            {
                LocalizationService.Current.Apply(language);
                OpenAndInspect(owner, model, dialog =>
                {
                    Assert.Equal(title, dialog.Title);
                    var texts = Visuals<TextBlock>(dialog).Where(text => text.IsVisible).Select(text => text.Text).ToArray();
                    Assert.Contains(title, texts);
                    Assert.Contains(subtitle, texts);
                    // O botão de Sensores usa o mesmo nome que o modal.
                    Assert.Equal(title, LocalizationService.Current["Sensors.DiskDetails"]);
                    return Task.CompletedTask;
                });
            }
        }
        finally { owner.Close(); LocalizationService.Current.Apply(LocalizationService.Portuguese); }
    });

    [Fact]
    public Task Second_open_while_the_modal_is_open_does_not_create_another_window() => WpfTestThread.Run(async () =>
    {
        var (model, _) = Model();
        var owner = HiddenOwner();
        try
        {
            Assert.False(DiskHealthWindow.IsOpen);
            OpenAndInspect(owner, model, dialog =>
            {
                Assert.True(DiskHealthWindow.IsOpen);
                DiskHealthWindow.Open(owner, model);
                DiskHealthWindow.Open(owner, model);
                Assert.Same(dialog, Assert.Single(Application.Current.Windows.OfType<DiskHealthWindow>()));
                return Task.CompletedTask;
            });
            Assert.False(DiskHealthWindow.IsOpen);
            Assert.Empty(Application.Current.Windows.OfType<DiskHealthWindow>());
        }
        finally { owner.Close(); }
    });

    [Fact]
    public Task Closing_cancels_the_load_owned_by_the_modal_and_releases_the_window() => WpfTestThread.Run(async () =>
    {
        using var release = new ManualResetEventSlim();
        var (model, reads) = Model(token =>
        {
            release.Wait(token);
            return Rc3FunctionalTests.TestDisks();
        });
        var owner = HiddenOwner();
        try
        {
            OpenAndInspect(owner, model, dialog =>
            {
                // Leitura ainda pendente: o modal mostra o estado de carregamento, não discos nem erro.
                Assert.Empty(model.Disks);
                Assert.Equal(LocalizationService.Source("DiskHealth.Loading"), model.Status);
                var empty = Assert.IsType<Border>(CardOf(dialog).FindName("EmptyState"));
                Assert.True(empty.IsVisible);
                Assert.True(Assert.IsType<Button>(dialog.FindName("CloseButton")).IsCancel);
                return Task.CompletedTask;
            }, settleMilliseconds: 250);
            Assert.False(DiskHealthWindow.IsOpen);

            release.Set();
            await Task.Delay(300);
            // O resultado chegou depois de o modal fechar e foi descartado: nada de atualização fantasma.
            Assert.Empty(model.Disks);
            Assert.Equal(1, reads());
            // Reabrir (ou abrir Manutenção) volta a ler normalmente.
            await model.LoadAsync(false);
            Assert.Equal(2, model.Disks.Count);
        }
        finally { release.Set(); owner.Close(); }
    });

    [Fact]
    public Task Refresh_in_the_modal_uses_the_shared_command_and_the_service_throttle() => WpfTestThread.Run(async () =>
    {
        var (model, reads) = Model();
        await model.LoadAsync(false);
        Assert.Equal(1, reads());
        var owner = HiddenOwner();
        try
        {
            OpenAndInspect(owner, model, async dialog =>
            {
                // Já carregado por outra tela (Manutenção ou Painel): abrir o modal não consulta o hardware de novo.
                Assert.Equal(1, reads());
                var refresh = Assert.IsType<Button>(dialog.FindName("RefreshButton"));
                Assert.Same(model.RefreshCommand, refresh.Command);
                refresh.Command.Execute(null);
                await Task.Delay(300);
                // Dentro da janela de reaproveitamento do serviço, atualizar não volta ao hardware.
                Assert.Equal(1, reads());
                Assert.Null(model.Status);
                Assert.Equal(2, model.Disks.Count);
            });
        }
        finally { owner.Close(); }
    });

    [Fact]
    public Task Unavailable_and_failed_readings_show_a_state_instead_of_health() => WpfTestThread.Run(async () =>
    {
        var owner = HiddenOwner();
        try
        {
            foreach (var (state, expected) in new[]
            {
                (ReadingState.NoReading, LocalizationService.Source("DiskHealth.Empty")),
                (ReadingState.Restricted, HardwareReading.StateLabel(ReadingState.Restricted)),
            })
            {
                var (model, _) = Model(_ => new DiskHealthReport(state, []));
                OpenAndInspect(owner, model, dialog =>
                {
                    var card = CardOf(dialog);
                    Assert.Equal(expected, model.Status);
                    Assert.True(model.IsEmpty);
                    var empty = Assert.IsType<Border>(card.FindName("EmptyState"));
                    Assert.True(empty.IsVisible);
                    Assert.Contains(Visuals<TextBlock>(empty), text => text.Text == expected);
                    // O cabeçalho do modal não repete o estado enquanto o corpo já o mostra.
                    Assert.False(Assert.IsType<TextBlock>(dialog.FindName("StatusLine")).IsVisible);
                    Assert.True(Assert.IsType<Button>(dialog.FindName("RefreshButton")).IsEnabled);
                    return Task.CompletedTask;
                });
            }

            var (broken, _) = Model(_ => throw new TimeoutException());
            OpenAndInspect(owner, broken, dialog =>
            {
                Assert.Equal(LocalizationService.Source("DiskHealth.Timeout"), broken.Status);
                Assert.Empty(broken.Disks);
                return Task.CompletedTask;
            });
        }
        finally { owner.Close(); }
    });

    [Fact]
    public Task Modal_is_keyboard_reachable_named_and_closes_with_the_cancel_button() => WpfTestThread.Run(async () =>
    {
        var (model, _) = Model();
        var owner = HiddenOwner();
        try
        {
            OpenAndInspect(owner, model, async dialog =>
            {
                var close = Assert.IsType<Button>(dialog.FindName("CloseButton"));
                var refresh = Assert.IsType<Button>(dialog.FindName("RefreshButton"));
                Assert.True(close.IsCancel);
                Assert.Equal(LocalizationService.Current["UI.Close"], close.Content);
                Assert.Equal(LocalizationService.Current["DiskHealth.Refresh"], AutomationProperties.GetName(refresh));
                Assert.Equal(AutomationHeadingLevel.Level1, AutomationProperties.GetHeadingLevel(
                    Assert.IsType<TextBlock>(dialog.FindName("HeaderTitle"))));
                Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(
                    Assert.IsType<TextBlock>(dialog.FindName("StatusLine"))));

                var buttons = Visuals<Button>(dialog).Where(button => button.IsVisible).ToArray();
                Assert.All(buttons, button => Assert.True(button.Focusable && button.IsTabStop && button.IsEnabled));
                Assert.All(buttons, button => Assert.NotNull(button.FocusVisualStyle));
                // Um "Mais detalhes" por disco, cada um nomeado pelo disco que abre.
                var details = buttons.Where(button => AutomationProperties.GetName(button) ==
                    LocalizationService.Current["DiskHealth.Details"]).ToArray();
                Assert.Equal(model.Disks.Count, details.Length);
                Assert.Equal(model.Disks.Select(disk => disk.Model), details.Select(button => AutomationProperties.GetHelpText(button)));

                // O Esc aciona o botão IsCancel: o mesmo caminho do Fechar e do X, sem código próprio.
                var closed = false;
                dialog.Closed += (_, _) => closed = true;
                ((IInvokeProvider)new ButtonAutomationPeer(close).GetPattern(PatternInterface.Invoke)).Invoke();
                await Task.Delay(300);
                Assert.True(closed);
            });
        }
        finally { owner.Close(); }
    });

    [Fact]
    public Task Closing_returns_focus_to_the_control_that_opened_the_modal() => WpfTestThread.Run(async () =>
    {
        var (model, _) = Model();
        var opener = new Button { Content = "Saúde dos Discos" };
        var owner = new Window { Content = opener, Width = 900, Height = 600 };
        PostRc22Etapa1.Hide(owner);
        owner.Show();
        try
        {
            Assert.True(opener.Focus());
            OpenAndInspect(owner, model, dialog =>
            {
                Assert.NotSame(opener, Keyboard.FocusedElement);
                return Task.CompletedTask;
            }, opener);
            Assert.Same(opener, FocusManager.GetFocusedElement(owner));
            Assert.True(opener.IsVisible);
        }
        finally { owner.Close(); }
    });

    [Theory]
    [InlineData(LocalizationService.Portuguese, AppTheme.Light, 780, 640, 1.0)]
    [InlineData(LocalizationService.Portuguese, AppTheme.Dark, 420, 360, 1.5)]
    [InlineData(LocalizationService.English, AppTheme.Light, 360, 320, 2.0)]
    [InlineData(LocalizationService.English, AppTheme.Dark, 780, 640, 1.25)]
    public Task Layout_scrolls_instead_of_clipping_in_each_language_theme_and_dpi(string language, AppTheme theme,
        double width, double height, double dpi) => WpfTestThread.Run(async () =>
    {
        var original = ThemeResources.Current;
        ThemeResources.Install(Application.Current.Resources, theme);
        LocalizationService.Current.Apply(language);
        var (model, _) = Model();
        var owner = HiddenOwner();
        try
        {
            OpenAndInspect(owner, model, dialog =>
            {
                dialog.Width = width;
                dialog.Height = height;
                VisualTreeHelper.SetRootDpi(dialog, new DpiScale(dpi, dpi));
                dialog.UpdateLayout();

                // O fundo e o texto vêm do tema ativo, não de cores fixas.
                Assert.Equal(((SolidColorBrush)Application.Current.Resources["WindowBgBrush"]).Color,
                    ((SolidColorBrush)dialog.Background).Color);
                Assert.Equal(((SolidColorBrush)Application.Current.Resources["TextPrimaryBrush"]).Color,
                    ((SolidColorBrush)dialog.Foreground).Color);

                var scroll = Assert.IsType<ScrollViewer>(dialog.FindName("DiskScroll"));
                var card = CardOf(dialog);
                Assert.Equal(ScrollBarVisibility.Disabled, scroll.HorizontalScrollBarVisibility);
                Assert.Equal(0, scroll.ScrollableWidth);
                Assert.True(card.ActualWidth <= scroll.ViewportWidth + 1, $"{card.ActualWidth} > {scroll.ViewportWidth}");
                // O que não cabe rola; o botão Fechar e o cabeçalho continuam dentro da janela.
                Assert.True(scroll.ExtentHeight > 0);
                if (scroll.ExtentHeight > scroll.ViewportHeight)
                    Assert.Equal(Visibility.Visible, scroll.ComputedVerticalScrollBarVisibility);
                var close = Assert.IsType<Button>(dialog.FindName("CloseButton"));
                var content = (FrameworkElement)dialog.Content;
                var bottom = close.TranslatePoint(new Point(0, close.ActualHeight), content).Y;
                Assert.True(bottom >= 0 && bottom <= content.ActualHeight + 1,
                    $"bottom={bottom} content={content.ActualHeight} dialog={dialog.ActualHeight}x{dialog.ActualWidth} h={height} dpi={dpi}");
                Assert.True(close.ActualWidth > 0 && scroll.ViewportHeight > 0);
                // Todos os discos continuam alcançáveis rolando até o fim.
                scroll.ScrollToEnd();
                dialog.UpdateLayout();
                Assert.Equal(model.Disks.Count, Assert.IsType<ItemsControl>(card.FindName("DiskList")).Items.Count);
                return Task.CompletedTask;
            });
        }
        finally
        {
            owner.Close();
            ThemeResources.Install(Application.Current.Resources, original);
            LocalizationService.Current.Apply(LocalizationService.Portuguese);
        }
    });

    [Theory]
    [InlineData("pt-BR", "Vida útil percentual não informada", AppTheme.Dark)]
    [InlineData("en-US", "Remaining life percentage not reported", AppTheme.Light)]
    [InlineData("es-ES", "Porcentaje de vida útil no informado", AppTheme.Dark)]
    public Task Maintenance_and_sensors_present_the_same_hdd_without_a_percentage(
        string language, string missingLife, AppTheme theme) => WpfTestThread.Run(async () =>
    {
        LocalizationService.Current.Apply(language);
        ThemeResources.Install(Application.Current.Resources, theme);

        var device = new HardwareDevice("disk/0", HardwareKind.Disk, "ST8000DM004-2U9188",
        [
            HardwareReading.Create("disk/0", LocalizationService.Source("Message.Type"), "HDD", "Fixture", DateTimeOffset.Now),
            HardwareReading.Create("disk/0", LocalizationService.Source("Message.Capacity"), "8 TB", "Fixture", DateTimeOffset.Now),
        ]);
        var sample = new DiskHealthSample(ReadingState.Available, DiskHealthState.Healthy, WindowsSmart.AtaSource,
        [
            new("PowerHours", "13,377 h"),
            new("Reallocated", "0"),
            new("Pending", "0"),
            new("Uncorrectable", "0"),
        ], 34)
        {
            FailurePrediction = new(ReadingState.Available, false),
            CollectedAt = DateTimeOffset.Now,
        };
        var (model, reads) = Model(_ => new DiskHealthReport(ReadingState.Available, [new(device, sample)]));
        await model.LoadAsync(false);
        var owner = HiddenOwner();
        try
        {
            var page = new MaintenancePage();
            var mainCard = Assert.IsType<DiskHealthCard>(page.FindName("DiskSection"));
            mainCard.DataContext = model;
            owner.Content = page;
            await owner.Dispatcher.InvokeAsync(() => owner.UpdateLayout(), DispatcherPriority.ApplicationIdle);
            Inspect(mainCard);
            OpenAndInspect(owner, model, dialog =>
            {
                Inspect(CardOf(dialog));
                var details = new DiskHealthDetailsWindow(model.Disks[0]);
                Assert.DoesNotContain(WindowsSmart.AtaSource, Assert.IsType<TextBlock>(details.FindName("ReadingStatus")).Text);
                Assert.Contains(missingLife, Assert.IsType<TextBlock>(details.FindName("Overview")).Text);
                details.Close();
                return Task.CompletedTask;
            });
            Assert.Equal(1, reads());
        }
        finally
        {
            owner.Close();
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        }

        void Inspect(DiskHealthCard card)
        {
            var list = Assert.IsType<ItemsControl>(card.FindName("DiskList"));
            var texts = Visuals<TextBlock>(list).Where(text => text.IsVisible).ToArray();
            var life = Assert.Single(texts, text => text.Text == missingLife);
            Assert.Equal(LocalizationService.Current["DiskHealth.LifeNotReportedHddTip"], life.ToolTip);
            Assert.DoesNotContain(texts, text => text.Text.Contains(WindowsSmart.AtaSource, StringComparison.Ordinal));
            Assert.DoesNotContain(Visuals<ProgressBar>(list), control => control.IsVisible);
        }
    });

    [Fact]
    public void Sensors_button_no_longer_routes_through_maintenance_and_the_shortcut_remains_elsewhere()
    {
        var views = Path.Combine(PostRc22Etapa1.SourceRoot(), "Views");
        var panel = File.ReadAllText(Path.Combine(views, "SensorPanel.xaml.cs"));
        Assert.DoesNotContain("OpenDiskHealth", panel);
        Assert.Contains("DiskHealthWindow.Open(", panel);
        // Manutenção e o atalho do Painel/Hardware continuam existindo.
        Assert.Contains("OpenDiskHealth", File.ReadAllText(Path.Combine(views, "DiskHealthCard.xaml.cs")));
        Assert.Contains("DiskSection", File.ReadAllText(Path.Combine(views, "MaintenancePage.xaml")));
        // O modal não cria outro leitor SMART: só o modelo e o cartão já usados em Manutenção.
        var window = File.ReadAllText(Path.Combine(views, "DiskHealthWindow.xaml.cs")) +
            File.ReadAllText(Path.Combine(views, "DiskHealthWindow.xaml"));
        Assert.DoesNotContain("WindowsSmart", window);
        Assert.DoesNotContain("DiskHealthService", window);
        Assert.Contains("DiskHealthCard", window);
    }

    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject =>
        StartupPresentationTests.Descendants<T>(root);
}
