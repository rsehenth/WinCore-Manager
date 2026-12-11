using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

/// <summary>Etapa 09 — a janela de backups carrega o XAML e expõe o ViewModel.</summary>
public sealed class Rc27Stage09BackupWindowTests
{
    [Fact]
    public Task BackupWindowLoadsWithViewModel() => WpfTestThread.Run(async () =>
    {
        var directory = Directory.CreateTempSubdirectory("wincore-09-backup-window-");
        try
        {
            var inventory = new ResidueBackupInventory(
                new FakeQuarantineService(), new TestSettings(directory.FullName),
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

    private sealed class TestSettings(string directory) : ISettingsService
    {
        public AppSettings Settings { get; } = new();
        public string DataDirectory { get; } = directory;
        public string HistoryDatabasePath => Path.Combine(DataDirectory, "history.db");
        public void Save() { }
    }
}
