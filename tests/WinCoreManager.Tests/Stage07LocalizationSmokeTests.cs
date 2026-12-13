using System.IO;
using Microsoft.Data.Sqlite;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;

namespace WinCoreManager.Tests;

public sealed class Stage07LocalizationSmokeTests
{
    [Theory]
    [InlineData("pt-BR", "Configurações")]
    [InlineData("en-US", "Settings")]
    [InlineData("es-ES", "Configuración")]
    public Task Language_selection_persists_and_history_sqlite_stays_integral(string language, string settingsLabel) =>
        WpfTestThread.Run(async () =>
        {
            var root = Directory.CreateTempSubdirectory("wincore-loc-smoke-").FullName;
            try
            {
                var local = Path.Combine(root, "local");
                var settings = new SettingsService(root, local);
                Assert.True(LocalizationService.Current.Select(settings, language));
                Assert.Equal(language, LocalizationService.Current.CultureName);
                Assert.Equal(settingsLabel, LocalizationService.Current["Message.Settings"]);
                Assert.False(string.IsNullOrWhiteSpace(LocalizationService.Current["Essentials.Title"]));
                Assert.False(string.IsNullOrWhiteSpace(LocalizationService.Current["Splash.Services"]));

                var reopened = new SettingsService(root, local);
                Assert.Equal(language, reopened.Settings.Language);
                var history = new HistoryService(reopened);
                await history.AddAsync(new HistoryRecord
                {
                    Type = HistoryType.Cleanup,
                    Target = "Smoke fixture",
                    Status = HistoryStatus.Success,
                    Message = settingsLabel,
                });
                Assert.Single(await history.RecentAsync(10));

                using (var connection = new SqliteConnection($"Data Source={reopened.HistoryDatabasePath};Pooling=False"))
                {
                    connection.Open();
                    using var command = connection.CreateCommand();
                    command.CommandText = "PRAGMA integrity_check;";
                    Assert.Equal("ok", command.ExecuteScalar() as string);
                }

                var second = new HistoryService(reopened);
                Assert.Single(await second.RecentAsync(10));
                Assert.Equal(language, LocalizationService.Current.CultureName);
            }
            finally
            {
                LocalizationService.Current.Apply(LocalizationService.Portuguese);
                SqliteConnection.ClearAllPools();
                Directory.Delete(root, recursive: true);
            }
        });
}
