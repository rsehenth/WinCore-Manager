using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using WinCoreManager.Localization;
using WinCoreManager.Services;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

// Stable Etapa 09C: MenuShowDelay through SPI_GETMENUSHOWDELAY/SPI_SETMENUSHOWDELAY, exact per-user backup,
// exact restoration (including absence and custom values), and localized presentation.
public sealed class StableEtapa09cTests
{
    private const string Sid = "S-1-5-21-1000";
    private const string OtherSid = "S-1-5-21-2000";

    [Theory]
    [InlineData("400", "String", "Conventional")]
    [InlineData("50", "String", "Optimized")]
    [InlineData("700", "DWord", "Custom")]
    [InlineData("abc", "String", "Invalid")]
    [InlineData("", "Other", "Invalid")]
    public void Read_distinguishes_conventional_optimized_custom_and_invalid_values(
        string raw, string kind, string expected)
    {
        var platform = new FakePlatform
        {
            Exists = true, Kind = Enum.Parse<MenuDelayRegistryKind>(kind), Raw = raw,
        };
        var status = Read(platform);
        Assert.Equal(Enum.Parse<MenuDelayState>(expected), status.Observation.State);
        Assert.Equal(400, status.Observation.EffectiveMilliseconds);
    }

    [Fact]
    public void Read_reports_a_missing_value_without_inventing_one()
    {
        var status = Read(new FakePlatform { Exists = false, Effective = 400 });
        Assert.Equal(MenuDelayState.Missing, status.Observation.State);
        Assert.False(status.Observation.Exists);
        Assert.Null(status.Observation.RawValue);
        Assert.Equal(400, status.Observation.EffectiveMilliseconds);
    }

    [Fact]
    public void Spi_constants_match_winuser_h_and_never_use_the_wheel_scroll_codes()
    {
        // Stable 1.0.0 fix: 0x0069 is SPI_SETWHEELSCROLLLINES, so the old read reset the wheel setting.
        // The test checks the constants only; it never calls SystemParametersInfo with live values.
        Assert.Equal(0x006Au, WindowsMenuShowDelayPlatform.SpiGetMenuShowDelay);
        Assert.Equal(0x006Bu, WindowsMenuShowDelayPlatform.SpiSetMenuShowDelay);
        Assert.NotEqual(0x0069u, WindowsMenuShowDelayPlatform.SpiGetMenuShowDelay);
        Assert.NotEqual(0x0069u, WindowsMenuShowDelayPlatform.SpiSetMenuShowDelay);
    }

    [Fact]
    public void Menu_delay_card_text_is_translated_for_english_and_spanish()
    {
        // Stable 1.0.0 fix: the MenuDelay.* family was missing from the translation catalog, so the card stayed in Portuguese.
        var en = new System.Globalization.CultureInfo("en-US");
        Assert.Equal("Registry: 400", PresentationText.Translate("Registro: 400", en));
        Assert.Equal("Conventional (400 ms)", PresentationText.Translate("Convencional (400 ms)", en));
        Assert.Equal("Original backup: 400.", PresentationText.Translate("Backup original: 400.", en));
    }

    [Fact]
    public void Reading_menu_delay_leaves_the_mouse_wheel_setting_unchanged()
    {
        // Live check on the real session, opt-in only: WINCORE_LIVE_SPI_CHECK=1. It reads only; it restores the
        // wheel value if a read ever changes it, so a regression cannot persist on the machine.
        if (Environment.GetEnvironmentVariable("WINCORE_LIVE_SPI_CHECK") != "1") return;

        var before = WheelScrollLines();
        var platform = new WindowsMenuShowDelayPlatform();
        MenuDelayObservation? observation = null;
        for (var i = 0; i < 20; i++) observation = platform.Read();
        var after = WheelScrollLines();
        if (after != before) SetWheelScrollLines(before);

        Assert.Equal(before, after);
        Assert.NotNull(observation!.EffectiveMilliseconds);
    }

    private static int WheelScrollLines()
    {
        var value = 0;
        Assert.True(SystemParametersInfoGet(0x0068, 0, ref value, 0));
        return value;
    }

    private static void SetWheelScrollLines(int value) =>
        Assert.True(SystemParametersInfoSet(0x0069, (uint)value, IntPtr.Zero, 0x0001 | 0x0002));

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoGet(uint action, uint uiParam, ref int value, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoSet(uint action, uint uiParam, IntPtr value, uint flags);

    [Fact]
    public async Task A_menu_delay_changed_after_it_was_shown_is_left_alone()
    {
        var platform = new FakePlatform { Exists = true, Kind = MenuDelayRegistryKind.String, Raw = "400" };
        var store = new MemoryStore();
        var service = new MenuShowDelayService(platform, store);
        var shown = (await service.ReadAsync(default)).Observation;
        (platform.Raw, platform.Effective) = ("300", 300);

        Assert.False((await service.ApplyAsync(true, shown)).Success);
        Assert.Equal("300", platform.Raw);
        Assert.Null(store.Backup);
        Assert.True((await service.ApplyAsync(true, (await service.ReadAsync(default)).Observation)).Success);
    }

    [Fact]
    public async Task Applying_from_the_conventional_400_ms_preserves_the_original_and_restores_it_exactly()
    {
        var platform = new FakePlatform { Exists = true, Kind = MenuDelayRegistryKind.String, Raw = "400" };
        var store = new MemoryStore();
        var service = new MenuShowDelayService(platform, store);

        var applied = await service.ApplyAsync(confirmed: true);

        Assert.True(applied.Success);
        Assert.NotNull(store.Backup);
        Assert.True(store.Backup.OriginalExists);
        Assert.Equal("400", store.Backup.OriginalContent);
        Assert.Equal(MenuDelayRegistryKind.String, store.Backup.OriginalKind);
        Assert.Equal(400, store.Backup.OriginalEffective);
        Assert.Equal(Sid, store.Backup.OwnerSid);
        Assert.Equal("50", platform.Raw);
        Assert.Equal(MenuDelayState.Optimized, (await service.ReadAsync(default)).Observation.State);

        var reverted = await service.RevertAsync(confirmed: true);

        Assert.True(reverted.Success);
        Assert.Equal("400", platform.Raw);
        Assert.Equal(MenuDelayRegistryKind.String, platform.Kind);
        Assert.Equal(400, platform.Effective);
        Assert.Null(store.Backup);
    }

    [Fact]
    public async Task Applying_from_a_custom_dword_restores_the_same_type_and_content()
    {
        var platform = new FakePlatform { Exists = true, Kind = MenuDelayRegistryKind.DWord, Raw = "350", Effective = 350 };
        var store = new MemoryStore();
        var service = new MenuShowDelayService(platform, store);

        Assert.True((await service.ApplyAsync(true)).Success);
        Assert.Equal("350", store.Backup!.OriginalContent);
        Assert.Equal(MenuDelayRegistryKind.DWord, store.Backup.OriginalKind);

        Assert.True((await service.RevertAsync(true)).Success);
        Assert.True(platform.Exists);
        Assert.Equal(MenuDelayRegistryKind.DWord, platform.Kind);
        Assert.Equal("350", platform.Raw);
        Assert.Equal(350, platform.Effective);
    }

    [Fact]
    public async Task An_already_optimized_value_needs_no_write_and_has_no_backup_to_revert()
    {
        var platform = new FakePlatform { Exists = true, Kind = MenuDelayRegistryKind.String, Raw = "50", Effective = 50 };
        var store = new MemoryStore();
        var service = new MenuShowDelayService(platform, store);

        var applied = await service.ApplyAsync(true);
        var reverted = await service.RevertAsync(true);

        Assert.True(applied.Success);
        Assert.Equal(0, platform.ApplyCalls);
        Assert.Null(store.Backup);
        Assert.False(reverted.Success);
        Assert.Contains("backup", reverted.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_missing_registry_value_is_saved_and_the_original_absence_is_restored()
    {
        var platform = new FakePlatform { Exists = false, Effective = 400 };
        var store = new MemoryStore();
        var service = new MenuShowDelayService(platform, store);

        Assert.True((await service.ApplyAsync(true)).Success);
        Assert.False(store.Backup!.OriginalExists);
        Assert.Null(store.Backup.OriginalContent);
        Assert.Equal(MenuDelayRegistryKind.None, store.Backup.OriginalKind);
        Assert.True(platform.Exists);
        Assert.Equal("50", platform.Raw);

        Assert.True((await service.RevertAsync(true)).Success);
        Assert.False(platform.Exists);
        Assert.Null(platform.Raw);
        Assert.Equal(400, platform.Effective);
    }

    [Fact]
    public async Task An_invalid_value_is_preserved_verbatim_and_the_effective_delay_is_restored()
    {
        var platform = new FakePlatform { Exists = true, Kind = MenuDelayRegistryKind.String, Raw = "abc", Effective = 400 };
        var store = new MemoryStore();
        var service = new MenuShowDelayService(platform, store);

        Assert.True((await service.ApplyAsync(true)).Success);
        Assert.Equal("abc", store.Backup!.OriginalContent);
        Assert.True((await service.RevertAsync(true)).Success);
        Assert.Equal("abc", platform.Raw);
        Assert.Equal(MenuDelayRegistryKind.String, platform.Kind);
        Assert.Equal(400, platform.Effective);
    }

    [Fact]
    public async Task A_registry_type_that_cannot_be_restored_exactly_is_never_changed()
    {
        // Etapa 09D: REG_EXPAND_SZ, REG_BINARY or REG_QWORD would come back as another type, so Apply refuses them.
        var platform = new FakePlatform { Exists = true, Kind = MenuDelayRegistryKind.Other, Raw = "400", Effective = 400 };
        var store = new MemoryStore();
        var service = new MenuShowDelayService(platform, store);

        var result = await service.ApplyAsync(true);

        Assert.False(result.Success);
        Assert.Equal(LocalizationService.Source("MenuDelay.UnsupportedType"), result.Message);
        Assert.Equal(0, platform.ApplyCalls);
        Assert.Equal(0, store.Saves);
        Assert.False(new MenuDelayCard(await service.ReadAsync(default)).CanApply);
        Assert.Throws<InvalidDataException>(() => new WindowsMenuShowDelayStore(
            Path.GetTempPath(), Sid).Save(new(Sid, true, MenuDelayRegistryKind.Other, "400", 400, 1)));
    }

    [Fact]
    public async Task Consecutive_applications_never_replace_the_first_backup_even_after_an_external_change()
    {
        var platform = new FakePlatform { Exists = true, Kind = MenuDelayRegistryKind.String, Raw = "400" };
        var store = new MemoryStore();
        var service = new MenuShowDelayService(platform, store);

        Assert.True((await service.ApplyAsync(true)).Success);
        platform.Set("200", MenuDelayRegistryKind.String, 200);
        Assert.True((await service.ApplyAsync(true)).Success);
        Assert.Equal("400", store.Backup!.OriginalContent);
        Assert.Equal("50", platform.Raw);

        platform.Set("123", MenuDelayRegistryKind.String, 123);
        Assert.True((await service.RevertAsync(true)).Success);
        Assert.Equal("400", platform.Raw);
        Assert.Equal(400, platform.Effective);
    }

    [Fact]
    public async Task A_new_service_instance_reads_the_same_exact_backup_and_can_restore_it()
    {
        var directory = Path.Combine(Path.GetTempPath(), "wincore-menu-delay-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var platform = new FakePlatform { Exists = true, Kind = MenuDelayRegistryKind.String, Raw = "400" };
            var first = new MenuShowDelayService(platform, new WindowsMenuShowDelayStore(directory, Sid));
            Assert.True((await first.ApplyAsync(true)).Success);

            var reopened = new MenuShowDelayService(platform, new WindowsMenuShowDelayStore(directory, Sid));
            var status = await reopened.ReadAsync(default);
            Assert.NotNull(status.Backup);
            Assert.Equal("400", status.Backup.OriginalContent);
            Assert.True(status.CanRevert);

            Assert.True((await reopened.RevertAsync(true)).Success);
            Assert.Equal("400", platform.Raw);
            Assert.Null(new WindowsMenuShowDelayStore(directory, Sid).Read());
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task A_backup_from_another_account_is_not_used_or_reported_as_restorable()
    {
        var platform = new FakePlatform { Exists = true, Kind = MenuDelayRegistryKind.String, Raw = "50", Effective = 50 };
        var store = new MemoryStore
        {
            Backup = new(OtherSid, true, MenuDelayRegistryKind.String, "400", 400, 1),
        };
        var service = new MenuShowDelayService(platform, store);

        var status = await service.ReadAsync(default);
        var reverted = await service.RevertAsync(true);

        Assert.Null(status.Backup);
        Assert.Equal("MenuDelay.BackupOtherUser", status.BackupProblemKey);
        Assert.False(status.CanRevert);
        Assert.False(reverted.Success);
        Assert.Equal(0, platform.RestoreCalls);
        Assert.Equal("50", platform.Raw);
    }

    [Fact]
    public async Task An_api_failure_changes_nothing_and_keeps_the_exact_original_backup()
    {
        var platform = new FakePlatform { Exists = true, Kind = MenuDelayRegistryKind.String, Raw = "400", FailApply = true };
        var store = new MemoryStore();
        var service = new MenuShowDelayService(platform, store);

        var result = await service.ApplyAsync(true);

        Assert.False(result.Success);
        Assert.NotEmpty(result.Message);
        Assert.Equal("400", platform.Raw);
        Assert.Equal("400", store.Backup!.OriginalContent);

        platform.FailApply = false;
        Assert.True((await service.RevertAsync(true)).Success);
        Assert.Equal("400", platform.Raw);
    }

    [Fact]
    public async Task A_store_failure_prevents_the_registry_change()
    {
        var platform = new FakePlatform { Exists = true, Kind = MenuDelayRegistryKind.String, Raw = "400" };
        var store = new MemoryStore { SaveError = new IOException("simulated") };
        var service = new MenuShowDelayService(platform, store);

        var result = await service.ApplyAsync(true);

        Assert.False(result.Success);
        Assert.Equal(0, platform.ApplyCalls);
        Assert.Equal("400", platform.Raw);
        Assert.Null(store.Backup);
    }

    [Fact]
    public async Task A_failed_revert_verification_keeps_the_backup_for_a_retry()
    {
        var platform = new FakePlatform { Exists = true, Kind = MenuDelayRegistryKind.String, Raw = "400" };
        var store = new MemoryStore();
        var service = new MenuShowDelayService(platform, store);
        Assert.True((await service.ApplyAsync(true)).Success);

        platform.IgnoreRestore = true;
        var failed = await service.RevertAsync(true);

        Assert.False(failed.Success);
        Assert.NotNull(store.Backup);

        platform.IgnoreRestore = false;
        Assert.True((await service.RevertAsync(true)).Success);
        Assert.Equal("400", platform.Raw);
    }

    [Fact]
    public async Task A_rejected_confirmation_does_not_read_write_or_save()
    {
        var platform = new FakePlatform { Exists = true, Kind = MenuDelayRegistryKind.String, Raw = "400" };
        var store = new MemoryStore();
        var service = new MenuShowDelayService(platform, store);

        Assert.False((await service.ApplyAsync(confirmed: false)).Success);
        Assert.False((await service.RevertAsync(confirmed: false)).Success);
        Assert.Equal(0, platform.ApplyCalls);
        Assert.Equal(0, platform.RestoreCalls);
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public void The_card_distinguishes_every_state_and_offers_revert_only_with_a_valid_backup()
    {
        var missing = new MenuDelayCard(new(new(MenuDelayState.Missing, false, MenuDelayRegistryKind.None, null, 400), null));
        var optimized = new MenuDelayCard(new(new(MenuDelayState.Optimized, true, MenuDelayRegistryKind.String, "50", 50), null));
        var withBackup = new MenuDelayCard(new(
            new(MenuDelayState.Optimized, true, MenuDelayRegistryKind.String, "50", 50),
            new(Sid, true, MenuDelayRegistryKind.String, "350", 350, 1)));

        Assert.Equal("Ausente no Registro", missing.ValueText);
        Assert.Equal("Valor ausente", missing.StateText);
        Assert.True(missing.CanApply);
        Assert.False(missing.CanRevert);
        Assert.Equal("50 ms", optimized.ValueText);
        Assert.Equal("Otimizado (50 ms)", optimized.StateText);
        Assert.False(optimized.CanApply);
        Assert.False(optimized.CanRevert);
        Assert.True(withBackup.CanRevert);
        Assert.Contains("350", withBackup.BackupText);
    }

    [Fact]
    public Task The_menu_delay_card_renders_the_state_and_both_actions() => WpfTestThread.Run(async () =>
    {
        var platform = new FakePlatform { Exists = true, Kind = MenuDelayRegistryKind.String, Raw = "400" };
        var fixture = new WindowsFeaturesFixture();
        var model = new TweaksViewModel(fixture.Tweaks, fixture.Restore, fixture.Confirmation, null,
            new MenuShowDelayService(platform, new MemoryStore()));
        await model.RefreshCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10));
        var page = new TweaksPage { DataContext = model };
        var window = new Window
        {
            Content = page, ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
            Width = 1000, Height = 800,
        };
        window.Show();
        try
        {
            window.UpdateLayout();
            var texts = Descendants<TextBlock>(window).SelectMany(text => text.Inlines.Count > 0
                ? text.Inlines.OfType<System.Windows.Documents.Run>().Select(run => run.Text)
                : new[] { text.Text }).ToArray();
            Assert.Contains("400 ms", texts);
            Assert.Contains("Convencional (400 ms)", texts);
            Assert.Contains("Valor atual", texts);
            Assert.True(model.HasMenuDelay);
            Assert.True(model.CanApplyMenuDelay);
            Assert.False(model.CanRevertMenuDelay);
            var card = Assert.IsType<Border>(page.FindName("MenuDelayCard"));
            Assert.Equal(Visibility.Visible, card.Visibility);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Menu_delay_sounds_only_for_confirmed_successful_changes() => WpfTestThread.Run(async () =>
    {
        var platform = new FakePlatform { Exists = true, Kind = MenuDelayRegistryKind.String, Raw = "400" };
        var fixture = new WindowsFeaturesFixture();
        var sounds = new StableEtapa09eTests.CountingSounds();
        var model = new TweaksViewModel(fixture.Tweaks, fixture.Restore, fixture.Confirmation, null,
            new MenuShowDelayService(platform, new MemoryStore()), sounds);
        await model.OpenAsync();
        await model.AdvancedRead;
        fixture.Confirmation.Accepted = false;
        await model.ApplyMenuDelayCommand.ExecuteAsync(null);
        Assert.Equal(0, sounds.Completions);
        fixture.Confirmation.Accepted = true;
        await model.ApplyMenuDelayCommand.ExecuteAsync(null);
        Assert.Equal(1, sounds.Completions);
        await model.RevertMenuDelayCommand.ExecuteAsync(null);
        Assert.Equal(2, sounds.Completions);
    });

    [Fact]
    public void The_application_registers_the_service_through_a_factory_for_its_internal_constructor()
    {
        var source = File.ReadAllText(Path.Combine(BenchmarkScoringTests.RepoRoot(),
            "src", "WinCoreManager", "App.xaml.cs"));
        Assert.Contains("AddSingleton(sp => new MenuShowDelayService(sp.GetRequiredService<IMenuShowDelayPlatform>()", source);
    }

    [Fact]
    public void The_description_and_state_labels_are_translated_in_all_three_languages()
    {
        var portuguese = CultureInfo.GetCultureInfo("pt-BR");
        var english = CultureInfo.GetCultureInfo("en-US");
        var spanish = CultureInfo.GetCultureInfo("es-ES");
        const string expected = "Reduz o tempo de espera para a abertura automática de submenus compatíveis do Windows de 400 ms (padrão convencional) para 50 ms, proporcionando uma interface mais responsiva. Não aumenta o desempenho do processador, da GPU ou o FPS em jogos.";
        Assert.Equal(expected, Text("MenuDelay.Description", portuguese));
        foreach (var culture in new[] { english, spanish })
        {
            var description = Text("MenuDelay.Description", culture);
            Assert.NotEqual(expected, description);
            Assert.Contains("50 ms", description);
            Assert.Contains("400 ms", description);
        }

        foreach (var key in new[]
                 {
                     "MenuDelay.Title", "MenuDelay.CurrentLabel", "MenuDelay.ValueMissing", "MenuDelay.ValueInvalid",
                     "MenuDelay.BackupOriginal", "MenuDelay.NoBackup", "MenuDelay.UnsupportedType",
                     "MenuDelay.State.Optimized", "MenuDelay.State.Unavailable",
                 })
        {
            var source = Text(key, portuguese);
            Assert.NotEqual(key, source);
            Assert.NotEqual(source, Text(key, english));
            Assert.NotEqual(source, Text(key, spanish));
        }

        Assert.Equal("Valor ausente", Text("MenuDelay.State.Missing", portuguese));
        Assert.Equal("Valor ausente", Text("MenuDelay.State.Missing", spanish));
        Assert.Equal("Value missing", Text("MenuDelay.State.Missing", english));
        Assert.Equal("Personalizado", Text("MenuDelay.State.Custom", portuguese));
        Assert.Equal("Personalizado", Text("MenuDelay.State.Custom", spanish));
        Assert.Equal("Custom", Text("MenuDelay.State.Custom", english));
        Assert.Equal("Valor no válido", Text("MenuDelay.State.Invalid", spanish));
        Assert.Equal("Convencional (400 ms)", Text("MenuDelay.State.Conventional", portuguese));
        Assert.Equal("Convencional (400 ms)", Text("MenuDelay.State.Conventional", spanish));
        Assert.Equal("Conventional (400 ms)", Text("MenuDelay.State.Conventional", english));
        Assert.Equal("Aplicar", Text("MenuDelay.Apply", portuguese));
        Assert.Equal("Aplicar", Text("MenuDelay.Apply", spanish));
        Assert.Equal("Apply", Text("MenuDelay.Apply", english));
        Assert.Equal("Revertir", Text("MenuDelay.Revert", spanish));
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static string Text(string key, CultureInfo culture) =>
        LocalizationService.Resources.GetString(key, culture) ?? "";

    private static MenuDelayStatus Read(FakePlatform platform) =>
        new MenuShowDelayService(platform, new MemoryStore()).ReadAsync(default).GetAwaiter().GetResult();

    private sealed class FakePlatform : IMenuShowDelayPlatform
    {
        public bool Exists { get; set; }
        public MenuDelayRegistryKind Kind { get; set; }
        public string? Raw { get; set; }
        public int? Effective { get; set; } = 400;
        public bool FailApply { get; set; }
        public bool IgnoreRestore { get; set; }
        public int ApplyCalls { get; private set; }
        public int RestoreCalls { get; private set; }

        public string CurrentUserSid() => Sid;

        public MenuDelayObservation Read()
        {
            if (!Exists) return new(MenuDelayState.Missing, false, MenuDelayRegistryKind.None, null, Effective);
            var parsed = MenuDelayObservation.Parse(Kind, Raw);
            var state = parsed is int value ? MenuDelayObservation.Classify(value) : MenuDelayState.Invalid;
            return new(state, true, Kind, Raw, Effective);
        }

        public void Apply(int milliseconds)
        {
            ApplyCalls++;
            if (FailApply) throw new Win32Exception(5);
            Set(milliseconds.ToString(CultureInfo.InvariantCulture), MenuDelayRegistryKind.String, milliseconds);
        }

        public void Restore(MenuDelayBackup backup)
        {
            RestoreCalls++;
            if (IgnoreRestore) return;
            Effective = backup.OriginalEffective;
            if (!backup.OriginalExists)
            {
                Exists = false;
                Kind = MenuDelayRegistryKind.None;
                Raw = null;
                return;
            }
            Exists = true;
            Kind = backup.OriginalKind;
            Raw = backup.OriginalContent;
        }

        internal void Set(string raw, MenuDelayRegistryKind kind, int effective)
        {
            Exists = true;
            Raw = raw;
            Kind = kind;
            Effective = effective;
        }
    }

    private sealed class MemoryStore : IMenuShowDelayStore
    {
        public MenuDelayBackup? Backup { get; set; }
        public Exception? SaveError { get; set; }
        public int Saves { get; private set; }

        public IDisposable Lock() => new NoOpLock();
        public MenuDelayBackup? Read() => Backup;
        public void Save(MenuDelayBackup backup)
        {
            Saves++;
            if (SaveError is not null) throw SaveError;
            Backup = backup;
        }

        public void Remove() => Backup = null;

        private sealed class NoOpLock : IDisposable
        {
            public void Dispose() { }
        }
    }
}
