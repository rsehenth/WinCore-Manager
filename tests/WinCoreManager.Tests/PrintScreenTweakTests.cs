using System.Globalization;
using System.IO;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using Xunit;

namespace WinCoreManager.Tests;

public sealed class PrintScreenTweakTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WinCore.PrintScreen." + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(26300, false, nameof(PrintScreenRegistryKind.None), null, nameof(PrintScreenSnippingState.DefaultEnabled), true)]
    [InlineData(22621, false, nameof(PrintScreenRegistryKind.None), null, nameof(PrintScreenSnippingState.DefaultEnabled), true)]
    [InlineData(19045, false, nameof(PrintScreenRegistryKind.None), null, nameof(PrintScreenSnippingState.DefaultDisabled), false)]
    [InlineData(17763, false, nameof(PrintScreenRegistryKind.None), null, nameof(PrintScreenSnippingState.DefaultDisabled), false)]
    [InlineData(17134, false, nameof(PrintScreenRegistryKind.None), null, nameof(PrintScreenSnippingState.Unavailable), null)]
    [InlineData(26300, true, nameof(PrintScreenRegistryKind.DWord), 0, nameof(PrintScreenSnippingState.Disabled), false)]
    [InlineData(26300, true, nameof(PrintScreenRegistryKind.DWord), 1, nameof(PrintScreenSnippingState.Enabled), true)]
    [InlineData(26300, true, nameof(PrintScreenRegistryKind.Other), null, nameof(PrintScreenSnippingState.Invalid), null)]
    public void Platform_classification_accurately_reflects_windows_version_and_registry_state(
        int osBuild, bool exists, string kindName, int? raw, string expectedStateName, bool? expectedEnabled)
    {
        var kind = Enum.Parse<PrintScreenRegistryKind>(kindName);
        var expectedState = Enum.Parse<PrintScreenSnippingState>(expectedStateName);
        var observation = WindowsPrintScreenSnippingPlatform.Classify(osBuild, exists, kind, raw);
        Assert.Equal(expectedState, observation.State);
        Assert.Equal(expectedEnabled, observation.EffectiveEnabled);
        if (osBuild < WindowsPrintScreenSnippingPlatform.MinimumSupportedBuild)
            Assert.NotNull(observation.Restriction);
    }

    [Fact]
    public async Task A_print_screen_value_changed_after_it_was_shown_is_left_alone()
    {
        var platform = new FakePrintScreenPlatform(osBuild: 26300, exists: false, rawValue: null);
        var service = new PrintScreenSnippingService(platform, new WindowsPrintScreenSnippingStore(_root, "S-1-5-21-100-1000"));
        var shown = (await service.ReadAsync(default)).Observation;
        platform.Apply(false);

        Assert.False((await service.SetEnabledAsync(enabled: false, confirmed: true, shown)).Success);
        var current = (await service.ReadAsync(default)).Observation;
        Assert.True((await service.SetEnabledAsync(enabled: true, confirmed: true, current)).Success);
        Assert.Equal(1, platform.RawValue);
    }

    [Fact]
    public async Task Disabling_from_windows11_default_saves_absent_backup_and_revert_deletes_value()
    {
        var platform = new FakePrintScreenPlatform(osBuild: 26300, exists: false, rawValue: null);
        var store = new WindowsPrintScreenSnippingStore(_root, "S-1-5-21-100-1000");
        var history = new FakeHistory();
        var service = new PrintScreenSnippingService(platform, store, history);

        var initial = await service.ReadAsync(default);
        Assert.Equal(PrintScreenSnippingState.DefaultEnabled, initial.Observation.State);
        Assert.True(initial.Observation.EffectiveEnabled);
        Assert.False(initial.CanRevert);

        var disable = await service.SetEnabledAsync(enabled: false, confirmed: true);
        Assert.True(disable.Success);
        Assert.True(platform.Exists);
        Assert.Equal(0, platform.RawValue);

        var afterDisable = await service.ReadAsync(default);
        Assert.Equal(PrintScreenSnippingState.Disabled, afterDisable.Observation.State);
        Assert.True(afterDisable.CanRevert);
        Assert.False(afterDisable.Backup!.OriginalExists);

        var revert = await service.RevertAsync(confirmed: true);
        Assert.True(revert.Success);
        Assert.False(platform.Exists);
        Assert.Null(platform.RawValue);

        var afterRevert = await service.ReadAsync(default);
        Assert.Equal(PrintScreenSnippingState.DefaultEnabled, afterRevert.Observation.State);
        Assert.False(afterRevert.CanRevert);
        Assert.Equal(2, history.Records.Count);
        Assert.All(history.Records, r => Assert.Equal(HistoryStatus.Success, r.Status));
    }

    [Fact]
    public async Task Unavailable_or_incompatible_setting_refuses_change_with_explanation()
    {
        var unsupported = new FakePrintScreenPlatform(osBuild: 15063, exists: false, rawValue: null);
        var service = new PrintScreenSnippingService(unsupported, new WindowsPrintScreenSnippingStore(_root, "S-1-5-21-100-1000"));

        var status = await service.ReadAsync(default);
        Assert.Equal(PrintScreenSnippingState.Unavailable, status.Observation.State);
        Assert.NotNull(status.Observation.Restriction);

        var result = await service.SetEnabledAsync(enabled: false, confirmed: true);
        Assert.False(result.Success);
        Assert.False(unsupported.Exists);

        var badType = new FakePrintScreenPlatform(osBuild: 26300, exists: true, rawValue: null, kind: PrintScreenRegistryKind.Other);
        var badService = new PrintScreenSnippingService(badType, new WindowsPrintScreenSnippingStore(_root, "S-1-5-21-100-1000"));
        var badResult = await badService.SetEnabledAsync(enabled: false, confirmed: true);
        Assert.False(badResult.Success);
    }

    [Fact]
    public void PrintScreen_strings_exist_in_all_three_supported_languages()
    {
        foreach (var culture in new[] { "pt-BR", "en-US", "es-ES" })
        {
            var info = CultureInfo.GetCultureInfo(culture);
            Assert.False(string.IsNullOrWhiteSpace(LocalizationService.Resources.GetString("PrintScreen.Title", info)));
            Assert.False(string.IsNullOrWhiteSpace(LocalizationService.Resources.GetString("PrintScreen.Description", info)));
            Assert.False(string.IsNullOrWhiteSpace(LocalizationService.Resources.GetString("PrintScreen.SessionHint", info)));
            Assert.False(string.IsNullOrWhiteSpace(LocalizationService.Resources.GetString("PrintScreen.Disable", info)));
            Assert.False(string.IsNullOrWhiteSpace(LocalizationService.Resources.GetString("PrintScreen.Enable", info)));
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class FakePrintScreenPlatform(int osBuild, bool exists, int? rawValue,
        PrintScreenRegistryKind kind = PrintScreenRegistryKind.None) : IPrintScreenSnippingPlatform
    {
        public bool Exists { get; private set; } = exists;
        public PrintScreenRegistryKind Kind { get; private set; } = exists && kind == PrintScreenRegistryKind.None ? PrintScreenRegistryKind.DWord : kind;
        public int? RawValue { get; private set; } = rawValue;

        public string CurrentUserSid() => "S-1-5-21-100-1000";

        public PrintScreenSnippingObservation Read() =>
            WindowsPrintScreenSnippingPlatform.Classify(osBuild, Exists, Kind, RawValue);

        public void Apply(bool enabled)
        {
            Exists = true;
            Kind = PrintScreenRegistryKind.DWord;
            RawValue = enabled ? 1 : 0;
        }

        public void Restore(PrintScreenSnippingBackup backup)
        {
            Exists = backup.OriginalExists;
            Kind = backup.OriginalKind;
            RawValue = backup.OriginalValue;
        }
    }

    private sealed class FakeHistory : IHistoryService
    {
        public List<HistoryRecord> Records { get; } = [];
        public Task AddAsync(HistoryRecord record) { Records.Add(record); return Task.CompletedTask; }
        public Task<IReadOnlyList<HistoryRecord>> QueryAsync(HistoryFilter filter) => Task.FromResult<IReadOnlyList<HistoryRecord>>(Records);
        public Task<IReadOnlyList<HistoryRecord>> RecentAsync(int count) => throw new NotSupportedException();
        public Task<int> ClearAsync() => throw new NotSupportedException();
        public Task<int> DeleteOlderThanAsync(DateTimeOffset cutoff) => throw new NotSupportedException();
    }
}
