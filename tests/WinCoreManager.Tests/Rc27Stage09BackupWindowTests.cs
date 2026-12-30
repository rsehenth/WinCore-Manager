using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>Etapa 09 — a janela de backups carrega o XAML e expõe o ViewModel.</summary>
public sealed partial class Rc27Stage09BackupTests
{
    [Fact]
    public Task BackupWindowLoadsWithViewModel() => WpfTestThread.Run(async () =>
    {
        var directory = Directory.CreateTempSubdirectory("wincore-09-backup-window-");
        try
        {
            var inventory = new ResidueBackupInventory(
                new FakeQuarantineService(), new WindowTestSettings(directory.FullName),
                ResiduePathRules.ForEnvironment(directory.FullName));
            var viewModel = new ResidueBackupViewModel(inventory);
            var window = new ResidueBackupWindow(viewModel);
            Assert.Same(viewModel, window.DataContext);
            Assert.Equal(Localization.LocalizationService.Source("Uninstaller.Backup.Title"), viewModel.Title);
            window.Close();
            await Task.CompletedTask;
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    });

    [Fact]
    public Task Stage13C_BackupCheckboxAutomationNameUsesProgramAndLocation() => WpfTestThread.Run(async () =>
    {
        using var fixture = new ResidueTestEnvironment("13c-backup-automation");
        var inventory = new ResidueBackupInventory(
            new FakeQuarantineService(), new WindowTestSettings(fixture.Root), fixture.Rules);
        var model = new ResidueBackupViewModel(inventory);
        var window = new ResidueBackupWindow(model);
        try
        {
            window.Show();
            await window.Dispatcher.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.ApplicationIdle);
            for (var i = 0; i < 100 && model.IsBusy; i++) await Task.Delay(10);
            Assert.False(model.IsBusy);
            var entry = new ResidueBackupEntry("fixture", "fixture", ResidueBackupStore.User, ResidueBackupKind.Selective,
                "Fixture Studio", ResidueCategory.File, DateTimeOffset.Now, 8, ResidueBackupState.Available,
                Path.Combine(fixture.Local, "cache.log"), null, CanRecover: true, CanDiscard: true);
            var row = new ResidueBackupRow(entry);
            model.Entries.Add(row);
            window.UpdateLayout();

            var check = Assert.Single(Descendants<CheckBox>(window), candidate => ReferenceEquals(candidate.DataContext, row));
            var peer = new CheckBoxAutomationPeer(check);
            Assert.Contains(entry.Program, peer.GetName());
            Assert.Contains(entry.Location, peer.GetName());
            Localization.LocalizationService.Current.Apply("en-US");
            Assert.StartsWith("Select backup for discard", peer.GetName());

            // A double click on a text cell used to open an editor bound to a get-only property, which throws.
            var grid = Assert.Single(Descendants<DataGrid>(window));
            foreach (var column in grid.Columns)
            {
                grid.CurrentCell = new DataGridCellInfo(row, column);
                Assert.False(grid.BeginEdit());
            }
        }
        finally { window.Close(); }

        static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match) yield return match;
                foreach (var descendant in Descendants<T>(child)) yield return descendant;
            }
        }
    });

    private sealed class WindowTestSettings(string directory) : ISettingsService
    {
        public AppSettings Settings { get; } = new();
        public string DataDirectory { get; } = directory;
        public string HistoryDatabasePath => Path.Combine(DataDirectory, "history.db");
        public void Save() { }
    }
}
