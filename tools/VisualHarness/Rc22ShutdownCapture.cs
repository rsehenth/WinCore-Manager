using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    // RC.22 Etapa 3: close confirmation and the S1 scheduled uninstall, with synthetic processes only.
    private static async Task CaptureRc22ShutdownAsync(MainWindow window, MainViewModel vm, string directory, string tag, double scale)
    {
        var fixture = App.Services.GetRequiredService<Rc20Fixture>();
        var log = new List<string> { $"Synthetic scenario · {LocalizationService.Current.CultureName} · {window.Width}×{window.Height} DIPs" };
        var maintenance = vm.Maintenance;
        var uninstall = vm.Uninstallers;
        var updates = vm.Updates;
        var verify = MaintenanceService.Tools.Single(tool => tool.Key == "sfc_verifyonly");
        var repair = MaintenanceService.Tools.Single(tool => tool.Key == "sfc_scannow");
        var active = new List<Task>();

        async Task NavigateAsync(ViewModelBase page)
        {
            vm.NavItems.Single(item => ReferenceEquals(item.ViewModel, page)).IsSelected = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
        }

        void Capture(string name) => Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-{name}.png"), scale);

        async Task CaptureDialogAsync(string name, int expectedOperations, bool expectClose)
        {
            var dialog = new ShutdownDialog(window, window.CollectShutdownPlan) { ShowActivated = false };
            dialog.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            dialog.UpdateLayout();
            var plan = dialog.Plan;
            if (plan.Operations.Count != expectedOperations || plan.PrimaryAction is null == expectClose)
                throw new InvalidOperationException($"Unexpected plan for {name}: {plan.Signature}");
            var content = (FrameworkElement)dialog.Content;
            var actions = (WrapPanel)dialog.FindName("Actions");
            var corner = actions.TranslatePoint(new Point(actions.ActualWidth, actions.ActualHeight), content);
            File.AppendAllText(Path.Combine(directory, $"{tag}-layout.txt"), $"{name}: window={dialog.ActualWidth}x{dialog.ActualHeight} " +
                $"content={content.ActualWidth}x{content.ActualHeight} actions-corner={corner} actions={actions.ActualWidth}x{actions.ActualHeight} " +
                $"buttons={string.Join(",", actions.Children.OfType<Button>().Select(b => $"{b.ActualWidth}x{b.ActualHeight}"))}{Environment.NewLine}");
            var scroll = (ScrollViewer)dialog.FindName("ListScroll");
            if (dialog.ActualHeight > 520.5 || scroll.ExtentHeight > scroll.ViewportHeight + 0.5 && scroll.ComputedVerticalScrollBarVisibility != Visibility.Visible)
                throw new InvalidOperationException($"Dialog overflow in {name}.");
            log.Add($"[{name}] {plan.Header} | {string.Join(" | ", plan.Lines)} | {string.Join(" | ", plan.Notes)} | {plan.Question} | " +
                string.Join(", ", ((WrapPanel)dialog.FindName("Actions")).Children.OfType<Button>().Select(button => button.Content)));
            // The window's own visual tree keeps the dialog margins; the content alone loses them in the brush.
            Shot((FrameworkElement)VisualTreeHelper.GetChild(dialog, 0), Path.Combine(directory, $"{tag}-{name}.png"), scale);
            dialog.Close();
        }

        try
        {
            await NavigateAsync(uninstall);
            if (uninstall.LoadCommand.ExecutionTask is { } loadedUninstall) await loadedUninstall;
            uninstall.AllSelected = true;
            await NavigateAsync(updates);
            if (updates.LoadCommand.ExecutionTask is { } loadedUpdates) await loadedUpdates;
            updates.AllSelected = true;
            await NavigateAsync(uninstall);
            Capture("01-uninstaller-normal");

            await NavigateAsync(maintenance);
            maintenance.ConfirmHandler = _ => Task.FromResult(true);
            active.Add(maintenance.RunToolCommand.ExecuteAsync(verify));
            await fixture.Servicing.Started.Task.WaitAsync(TimeSpan.FromSeconds(8));
            await CaptureDialogAsync("02-close-one-operation", 1, expectClose: true);

            await NavigateAsync(updates);
            updates.ReviewBatch = _ => true;
            active.Add(updates.UpdateSelectedCommand.ExecuteAsync(null));
            await fixture.Update.Started.Task.WaitAsync(TimeSpan.FromSeconds(8));
            await CaptureDialogAsync("03-close-several-operations", 2, expectClose: true);

            await NavigateAsync(uninstall);
            uninstall.AllSelected = true;
            if (!uninstall.ShowScheduleUninstall || uninstall.ScheduleDisabledReason is not null)
                throw new InvalidOperationException("The schedule action should be offered during the update queue.");
            Capture("04-uninstaller-schedule-offered");
            uninstall.ConfirmHandler = _ => Task.FromResult(true);
            await uninstall.ScheduleUninstallAfterUpdatesCommand.ExecuteAsync(null);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if (!uninstall.HasScheduledUninstall) throw new InvalidOperationException("Schedule was not registered.");
            Capture("05-uninstall-scheduled");
            await CaptureDialogAsync("06-close-with-schedule", 2, expectClose: true);

            uninstall.CancelScheduledUninstallCommand.Execute(null);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if (!uninstall.ScheduleUninstallAfterUpdatesCommand.CanExecute(null)) throw new InvalidOperationException("A cancelled request must be renewable.");
            await Task.Delay(400); // Let the button's enable transition finish before the picture.
            Capture("07-schedule-cancelled");
            await uninstall.ScheduleUninstallAfterUpdatesCommand.ExecuteAsync(null);
            fixture.Servicing.Finish.TrySetResult();
            fixture.Update.Finish.TrySetResult();
            await Task.WhenAll(active).WaitAsync(TimeSpan.FromSeconds(20));
            await fixture.Uninstall.Started.Task.WaitAsync(TimeSpan.FromSeconds(8));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if (updates.IsUpdating || !uninstall.IsUninstalling) throw new InvalidOperationException("The scheduled uninstall must run alone.");
            Capture("08-scheduled-uninstall-running");
            await CaptureDialogAsync("09-close-external-process", 1, expectClose: true);
            fixture.Uninstall.Finish.TrySetResult();
            await uninstall.ScheduledStart.WaitAsync(TimeSpan.FromSeconds(20));

            await NavigateAsync(maintenance);
            maintenance.ConfirmHandler = _ => Task.FromResult(true); // The page installs its real dialog on every visit.
            active.Add(maintenance.RunToolCommand.ExecuteAsync(repair));
            await fixture.Repair.Started.Task.WaitAsync(TimeSpan.FromSeconds(8));
            await CaptureDialogAsync("10-close-critical", 1, expectClose: false);
            fixture.Repair.Finish.TrySetResult();
            await Task.WhenAll(active);
            File.WriteAllLines(Path.Combine(directory, $"{tag}-plans.txt"), log);
        }
        finally
        {
            fixture.Servicing.Finish.TrySetResult();
            fixture.Update.Finish.TrySetResult();
            fixture.Uninstall.Finish.TrySetResult();
            fixture.Repair.Finish.TrySetResult();
            await Task.WhenAll(active);
        }
    }
}
