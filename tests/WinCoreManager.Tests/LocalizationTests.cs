using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Xml.Linq;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

public class LocalizationTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");

    [Theory]
    [InlineData("Summary")]
    [InlineData("Enabled")]
    [InlineData("Disabled")]
    [InlineData("Guidance")]
    public void Privacy_service_guidance_is_specific_and_localized_for_the_entire_catalog(string section)
    {
        var catalog = WinCoreManager.Services.Functional.PrivacyServiceInventory.Catalog;
        Assert.Equal(16, catalog.Length);
        var localized = catalog.Select(name => $"Privacy.Service.{name}.{section}").Select(key =>
        {
            var source = LocalizationService.Source(key);
            Assert.NotEqual(key, source);
            var english = LocalizationService.Resources.GetString(key, English);
            Assert.NotNull(english);
            Assert.NotEqual(source, english);
            return english;
        });
        Assert.Equal(catalog.Length, localized.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData("Atual · 5 minutos", "Current · 5 minutes")]
    [InlineData("Atual · Nunca", "Current · Never")]
    public void Current_value_line_is_fully_translated(string source, string expected) =>
        Assert.Equal(expected, PresentationText.Translate(source, English));

    // Construir centenas de regex NonBacktracking de uma vez atrasava a abertura em inglês em cerca de 1 s.
    [Fact]
    public void Translation_catalog_builds_each_non_backtracking_regex_only_when_needed()
    {
        const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var catalog = typeof(PresentationText).GetMethod("BuildCatalog", Hidden)!.Invoke(null, [English])!;
        var templates = ((System.Collections.IEnumerable)catalog.GetType().GetProperty("Templates")!.GetValue(catalog)!)
            .Cast<object>().Select(template => (Lazy<Regex>)template.GetType().GetProperty("Pattern")!.GetValue(template)!)
            .ToArray();

        Assert.NotEmpty(templates);
        Assert.DoesNotContain(templates, pattern => pattern.IsValueCreated);
        Assert.True(templates[0].Value.Options.HasFlag(RegexOptions.NonBacktracking));
    }

    [Fact]
    public Task Audit12H05_loaded_pages_recompose_multiple_warnings_on_language_switch() => WpfTestThread.Run(async () =>
    {
        var fixture = new WindowsFeaturesFixture();
        fixture.Tools.Available = false;
        fixture.Disk.Catalog = [];
        var cleanup = new CleanupPage { DataContext = fixture.CleanupPage };
        var tweaks = new TweaksPage { DataContext = fixture.TweaksPage };
        var restore = new SystemRestoreCard { DataContext = fixture.TweaksPage };
        var window = new Window
        {
            ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
            Content = new StackPanel { Children = { cleanup, tweaks, restore } }
        };
        window.Show();
        try
        {
            await fixture.CleanupPage.RefreshCommand.ExecuteAsync(null);
            await fixture.TweaksPage.RefreshCommand.ExecuteAsync(null);
            string[] Displayed() => Descendants<TextBlock>(window).Select(text => text.Text).ToArray();
            var loc = LocalizationService.Current;
            loc.Apply(LocalizationService.English);
            window.UpdateLayout();
            Assert.Contains("No registered categories were found. Windows Disk Cleanup is unavailable.", Displayed());
            Assert.Contains("Performance Options unavailable.", Displayed());
            Assert.Contains("System Protection unavailable.", Displayed());
            loc.Apply(LocalizationService.Portuguese);
            window.UpdateLayout();
            Assert.Contains(fixture.CleanupPage.Status.Render(Portuguese), Displayed());
            Assert.Contains(fixture.TweaksPage.PerformanceStatus.Render(Portuguese), Displayed());
            Assert.Contains(fixture.TweaksPage.ProtectionStatus.Render(Portuguese), Displayed());
            Assert.DoesNotContain("Performance Options unavailable.", Displayed());
            Assert.DoesNotContain("System Protection unavailable.", Displayed());
        }
        finally { window.Close(); }
    });

    [Fact]
    public async Task Audit12H06_async_wpf_cases_have_exclusive_culture_scope()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = WpfTestThread.Run(async () =>
        {
            LocalizationService.Current.Apply(LocalizationService.English);
            entered.SetResult();
            await release.Task;
            Assert.Equal(LocalizationService.English, LocalizationService.Current.CultureName);
        });
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var second = WpfTestThread.Run(() =>
            {
                Assert.Equal(LocalizationService.Portuguese, LocalizationService.Current.CultureName);
                Assert.Equal(LocalizationService.Portuguese, CultureInfo.CurrentUICulture.Name);
                return Task.CompletedTask;
            });
            release.SetResult();
            await Task.WhenAll(first, second);
        }
        finally { release.TrySetResult(); }
    }

    [Theory]
    [InlineData("{}", "pt-BR")]
    [InlineData("""{"Language":"es-ES"}""", "es-ES")]
    [InlineData("""{"Language":"es-MX"}""", "es-ES")]
    [InlineData("""{"Language":"fr-FR"}""", "pt-BR")]
    [InlineData("""{"Language":{"invalid":true}}""", "pt-BR")]
    [InlineData("""{"Language":"EN-us"}""", "en-US")]
    public Task Settings_legacy_or_invalid_language_preserves_other_preferences(string input, string expected) => WpfTestThread.Run(() =>
    {
        var root = new TestSettings().DataDirectory;
        Directory.CreateDirectory(root);
        var json = input.Insert(1, "\"HistoryRetentionDays\":17,\"Theme\":\"Light\"" +
            (input == "{}" ? "" : ","));
        File.WriteAllText(Path.Combine(root, "settings.json"), json);
        var settings = new SettingsService(root, Path.Combine(root, "local"));
        var localization = new LocalizationService();
        localization.Apply(settings.Settings.Language);
        Assert.Equal(expected, localization.CultureName);
        Assert.Equal("Light", settings.Settings.Theme);
        Assert.Equal(17, settings.Settings.HistoryRetentionDays);
        Assert.True(localization.Select(settings, "en-US"));
        var reopened = new SettingsService(root, Path.Combine(root, "local"));
        Assert.Equal("en-US", reopened.Settings.Language);
        Assert.Equal("Light", reopened.Settings.Theme);
        Assert.Equal(17, reopened.Settings.HistoryRetentionDays);
        return Task.CompletedTask;
    });

    [Fact]
    public void Resources_have_unique_keys_matching_placeholders_and_valid_references()
    {
        var directory = SourceRoot();
        var pt = ReadResources(Path.Combine(directory, "Localization", "Strings.resx"));
        var en = ReadResources(Path.Combine(directory, "Localization", "Strings.en-US.resx"));
        var es = ReadResources(Path.Combine(directory, "Localization", "Strings.es.resx"));
        Assert.Equal(pt.Keys.Order(), en.Keys.Order());
        Assert.Equal(pt.Keys.Order(), es.Keys.Order());
        foreach (var (key, text) in pt)
        {
            // A letter, question marks and another letter: accents lost in an encoding conversion.
            Assert.All([text, en[key], es[key]], value => Assert.DoesNotMatch(@"\p{L}\?+\p{L}|\uFFFD", value));
            var ptArguments = Arguments(text);
            Assert.Equal(ptArguments, Arguments(en[key]));
            Assert.Equal(ptArguments, Arguments(es[key]));
            Assert.False(string.IsNullOrWhiteSpace(en[key]), key);
            Assert.False(string.IsNullOrWhiteSpace(es[key]), key);
            Assert.Equal(en[key], LocalizationService.Resources.GetString(key, English)?.ReplaceLineEndings("\n"));
            Assert.Equal(es[key], LocalizationService.Resources.GetString(key, Spanish)?.ReplaceLineEndings("\n"));
        }

        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                           !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            var extension = Path.GetExtension(file);
            if (extension is not (".xaml" or ".cs"))
            {
                continue;
            }
            var references = Regex.Matches(File.ReadAllText(file), extension == ".xaml"
                ? @"(?:\{loc:Loc |FormatKey=)([\w.]+)"
                : """LocalizationService\.(?:Source|Current\[)\(?"([\w.]+)" """.TrimEnd());
            foreach (Match reference in references)
            {
                Assert.True(pt.ContainsKey(reference.Groups[1].Value), $"{file}: {reference.Groups[1].Value}");
            }
        }
    }

    [Fact]
    public void Xaml_visible_literals_are_resources_or_product_identifiers()
    {
        var source = SourceRoot();
        var properties = new HashSet<string>
        {
            "Text", "Content", "Header", "ToolTip", "Title", "AutomationProperties.Name",
            "AutomationProperties.HelpText", "AutomationProperties.ItemStatus", "Tag",
        };
        var product = new HashSet<string> { "W", "WinCore Manager", "https://github.com/rsehenth" };
        var files = Directory.EnumerateFiles(Path.Combine(source, "Views"), "*.xaml")
            .Append(Path.Combine(source, "MainWindow.xaml"));
        foreach (var file in files)
        {
            foreach (var element in XDocument.Load(file).Descendants())
            {
                foreach (var attribute in element.Attributes())
                {
                    var property = attribute.Name.LocalName == "Value" && element.Name.LocalName == "Setter"
                        ? (string?)element.Attribute("Property") ?? "" : attribute.Name.LocalName;
                    var text = attribute.Value.Trim();
                    // Tag also carries WcSymbol ids; an id with a vector source is not visible text.
                    if (properties.Contains(property) && !text.StartsWith('{') &&
                        text.Any(char.IsLetter) && !product.Contains(text) &&
                        !(property == "Tag" && File.Exists(Path.Combine(source, "Assets", "Symbols", text + ".svg"))))
                    {
                        Assert.Fail($"{Path.GetFileName(file)}: {attribute}");
                    }
                }
            }
        }
    }

    [Fact]
    public void Presentation_code_has_no_detectable_hardcoded_portuguese_except_known_inputs()
    {
        var source = SourceRoot();
        var allowed = new HashSet<string> { "Português (Brasil)", "Español (internacional)", "Placa de vídeo", "Memória RAM", "Ativação" };
        var files = Directory.EnumerateFiles(Path.Combine(source, "Views"), "*.cs")
            .Concat(Directory.EnumerateFiles(Path.Combine(source, "ViewModels"), "*.cs"));
        foreach (var file in files)
        {
            foreach (var line in File.ReadLines(file).Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)))
            {
                foreach (Match match in Regex.Matches(line, @"""(?:[^""\\]|\\.)*"""))
                {
                    var literal = match.Value[1..^1];
                    if (Regex.IsMatch(literal, "[À-ÖØ-öø-ÿ]"))
                    {
                        Assert.Contains(literal, allowed);
                    }
                }
            }
        }
    }

    [Fact]
    public void Presentation_text_translates_dynamic_messages_to_spanish()
    {
        var spanish = CultureInfo.GetCultureInfo("es-ES");
        Assert.Equal("Idioma cambiado.", PresentationText.Translate(LocalizationService.Source("Message.LanguageApplied"), spanish));
        Assert.Equal("Configuración", LocalizationService.Resources.GetString("Message.Settings", spanish));
    }

    [Theory]
    [InlineData("pt-BR", "23/11/2026", "31,5 °C")]
    [InlineData("en-US", "11/23/2026", "31.5 °C")]
    [InlineData("es-ES", "23/11/2026", "31,5 °C")]
    public void Typed_dates_and_measurements_use_the_display_culture(string language, string date, string temperature)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        var timestamp = new DateTime(2026, 11, 23);
        Assert.Equal(date, HardwareReading.Create("pc", "date", timestamp, "Windows", default).Render(culture));
        Assert.Equal(temperature, HardwareReading.Create("gpu", "temperature", 31.5, "NVML", default, "°C").Render(culture));
        Assert.Equal(language == "en-US" ? "1.07 GB" : "1,07 GB", HardwareReading.FormatBytes(1UL << 30, culture));
        Assert.Equal("Core i7-14700K", HardwareReading.Create("cpu", "CPU", "Core i7-14700K", "WMI", default).Render(culture));
        Assert.Equal("Painel", HardwareReading.Create("device", "Model", "Painel", "WMI", default).Render(culture));
        var dates = new[] { timestamp, new DateTime(2026, 2, 28) };
        Assert.Equal(2, dates.Order().First().Month);
    }

    [Fact]
    public Task Fallback_messages_and_plural_counts_are_observable() => WpfTestThread.Run(() =>
    {
        var loc = new LocalizationService();
        var changes = new List<string?>();
        loc.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        Assert.Equal("Configurações", LocalizationService.Source("Message.Settings"));
        loc.Apply("en-US");
        Assert.Contains("Item[]", changes);
        Assert.Equal("unknown.key", loc["unknown.key"]);
        Assert.Equal("Cancel", loc.Format("UI.Cancel"));
        Assert.Equal("Atualizar", LocalizationService.Resources.GetString("UI.Refresh", CultureInfo.GetCultureInfo("fr-FR")));
        Assert.Equal("1 entry found", PresentationText.Translate("1 entrada encontrada", English));
        Assert.Equal("2 entries found", PresentationText.Translate(LocalizationService.Source("Message.0EntriesFound", 2), English));
        Assert.Equal("Theme changed to Dark.", PresentationText.Translate("Aparência alterada para Dark — Escuro.", English));
        Assert.Equal("32 GiB installed", PresentationText.Translate("32 GiB instalados", English));
        Assert.Equal("Review recommended", PresentationText.Translate("Atenção revisar", English));
        Assert.Equal("Size: 20.97 MB", StorageSize.ConvertLegacyHistory("Size: 20 MiB", English));
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark)]
    [InlineData("en-US", AppTheme.Light)]
    public Task DialogosReaisCarregamNosDoisTemasEIdiomas(string language, AppTheme theme) => WpfTestThread.Run(() =>
    {
        var loc = LocalizationService.Current;
        var previous = loc.Culture.Name;
        loc.Apply(language);
        ThemeResources.Install(Application.Current.Resources, theme);
        try
        {
            Window[] dialogs =
            [
                new UninstallConfirmDialog(new() { Title = "Fixture", Description = "", ItemCount = 1, Effects = "", Warnings = [], CommandText = "test.exe" }),
                new MaintenanceConfirmDialog(new() { Title = "Fixture", Description = "", CommandText = "test.exe", Effects = "", TypicalDuration = "" }),
                new ResidueCleanupConfirmDialog(new() { Title = "Fixture", Description = "", Items = [], BlockedReasons = [] }),
            ];
            foreach (var dialog in dialogs)
            {
                try
                {
                    Assert.False(Assert.IsType<Button>(dialog.FindName("ConfirmButton")).IsDefault);
                    dialog.Measure(new Size(1024, 720));
                }
                finally
                {
                    dialog.Close();
                }
            }

            var offer = new PostUninstallOfferDialog(new() { ConfirmedPrograms = [new() { Name = "Fixture" }], AllResults = [] });
            try
            {
                Assert.Equal(loc["Uninstaller.Offer.Title"], offer.Title);
                Assert.Same(offer.FindResource("Art.uninstaller"), Assert.IsType<Image>(offer.FindName("ModuleBadge")).Source);
                offer.Measure(new Size(1024, 720));
            }
            finally { offer.Close(); }

            var manual = (Window)Activator.CreateInstance(typeof(ManualResidueDialog), nonPublic: true)!;
            try { manual.Measure(new Size(1024, 720)); }
            finally { manual.Close(); }

            foreach (var confirmation in new[] { false, true })
            {
                var dialog = (Window)Activator.CreateInstance(typeof(LocalizedDialog),
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null,
                    [null, "Fixture", "Fixture", "Common.OK", confirmation, "Updater.Later"], null)!;
                try
                {
                    dialog.Measure(new Size(1024, 720));
                    Assert.Equal(!confirmation, Assert.IsType<Button>(dialog.FindName("AcceptButton")).IsDefault);
                }
                finally { dialog.Close(); }
            }
        }
        finally
        {
            loc.Apply(previous);
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        }
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark)]
    [InlineData("en-US", AppTheme.Light)]
    [InlineData("es-ES", AppTheme.FullWhite)]
    public Task TodasAsAbasRenderizamComCulturaETemaSelecionados(string language, AppTheme theme) => WpfTestThread.Run(() =>
    {
        var loc = LocalizationService.Current;
        var previous = loc.Culture.Name;
        loc.Apply(language);
        ThemeResources.Install(Application.Current.Resources, theme);
        try
        {
            UserControl[] pages =
            [
                new DashboardPage(), new EssentialsPage(), new UpdatesPage(), new MaintenancePage(), new UninstallersPage(),
                new StartupPage(), new CleanupPage(), new TweaksPage(), new HardwarePage(),
                new HistoryPage(), new SettingsPage(), new AboutPage(),
            ];
            foreach (var page in pages)
            {
                page.Measure(new Size(1024, 720));
                page.Arrange(new Rect(0, 0, 1024, 720));
                Assert.NotEmpty(Descendants<TextBlock>(page));
            }

            var formatted = (string)new WinCoreManager.Helpers.DurationConverter()
                .Convert(1500L, typeof(string), null!, loc.Culture);
            Assert.Equal(language == "en-US" ? "1.5 s" : "1,5 s", formatted);
            // RC.25 Etapa 9 (A1): the service emits source text; the presentation formats it for the active culture.
            Assert.Equal(language == "en-US" ? "1.61 GB" : "1,61 GB", PresentationText.Translate(
                WinCoreManager.Services.WindowsFeatures.CleanupService.FormatBytes(1536L * 1024 * 1024), loc.Culture));
            var name = LocalizationService.Source("Message.Uninstalling0", "1,5 GB");
            Assert.Contains("1,5 GB", PresentationText.Translate(name, loc.Culture));
        }
        finally
        {
            loc.Apply(previous);
            ThemeResources.Install(Application.Current.Resources, AppTheme.Dark);
        }
        return Task.CompletedTask;
    });

    [Fact]
    public Task WindowsSettingsConfirmationIsShownInTheSelectedLanguage() => WpfTestThread.Run(async () =>
    {
        var fixture = new WindowsFeaturesFixture();
        await fixture.TweaksPage.RefreshCommand.ExecuteAsync(null);
        var loc = LocalizationService.Current;
        loc.Apply(LocalizationService.English);
        try
        {
            fixture.Confirmation.Accepted = false;
            var row = fixture.TweaksPage.Power.First(item => item.CanEdit);
            row.Choice = row.Choices.First(choice => choice.Value != row.Reading.Current);
            await fixture.TweaksPage.ApplyCommand.ExecuteAsync(row);
            var message = Assert.Single(fixture.Confirmation.Requests).Message;
            Assert.DoesNotContain("Atual", message);
            Assert.DoesNotContain("Plano de energia", message);
            Assert.Contains("Undo last change", message);
        }
        finally { loc.Apply(LocalizationService.Portuguese); }
    });

    [Fact]
    public void WindowsSettingsAndPrintScreenTextsAreTranslated()
    {
        var backup = LocalizationService.Source("PrintScreen.BackupOriginal",
            LocalizationService.Source("PrintScreen.BackupValueEnabled"));
        Assert.Equal("Original backup saved: Enabled (1)", PresentationText.Translate(backup, English));
        var custom = LocalizationService.Source("WindowsSettings.CustomValue", LocalizationService.Source("Message.1Hour"));
        Assert.DoesNotContain("hora", PresentationText.Translate(custom, English));
        Assert.Contains("(custom value)", PresentationText.Translate(custom, English));
    }

    [Fact]
    public void HistoricoRotulaLimpezaENomesDeAplicativosPermanecemLiterais()
    {
        var converter = new WinCoreManager.Helpers.HistoryTypeToLabelConverter();
        foreach (var type in Enum.GetValues<HistoryType>())
            Assert.False(string.IsNullOrEmpty((string) converter.Convert(type, typeof(string), null!, English)));

        var message = LocalizationService.Source("Message.Uninstalling0", "Inicializar");
        Assert.Contains("Inicializar", PresentationText.Translate(message, English));
        Assert.DoesNotContain("Startup", PresentationText.Translate(message, English));
        Assert.Contains("\n", PresentationText.Translate(message + "\n" + message, English));
        var warning = LocalizationService.Source("Message.ReviewRequiredSharedDependencyOrUnrecognizedApp");
        Assert.Contains("only if", PresentationText.Translate(warning, English));
    }

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark)]
    [InlineData("en-US", AppTheme.Light)]
    [InlineData("es-ES", AppTheme.Dark)]
    public Task Settings_layers_keep_theme_selection_and_update_in_place(string language, AppTheme theme) => WpfTestThread.Run(async () =>
    {
        var loc = LocalizationService.Current;
        loc.Apply("pt-BR");
        var settings = new TestSettings();
        var themes = new ThemeService(settings, Application.Current);
        themes.Apply(theme);
        var vm = new SettingsViewModel(settings, new HistoryService(settings), new OfflineWinGet(), themes);
        var page = new SettingsPage { DataContext = vm };
        var window = new Window { Content = page, Width = 840, Height = 420, ShowInTaskbar = false };
        window.Show();
        try
        {
            var selector = Assert.IsType<ComboBox>(page.FindName("LanguageSelector"));
            selector.SelectedItem = vm.Languages.Single(option => option.Code == language);
            await Task.Yield();
            window.UpdateLayout();

            var texts = Descendants<TextBlock>(page).Select(t => t.Text).ToArray();
            Assert.Contains(language switch
            {
                "en-US" => "Settings",
                "es-ES" => "Configuración",
                _ => "Configurações",
            }, texts);
            Assert.Contains(loc["Updater.Simple.Title"], texts);
            Assert.Contains(loc["Updater.Simple.Idle"], texts);
            Assert.Null(page.FindName("WinGetInactivitySelector"));
            Assert.Equal(theme, themes.Current);
            Assert.Equal(language, loc.CultureName);
            themes.Select(theme == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark);
            Assert.Equal(language, loc.CultureName);
            Assert.Same(page, window.Content);
        }
        finally
        {
            window.Close();
            loc.Apply("pt-BR");
            themes.Apply(AppTheme.Dark);
        }
    });

    [Fact]
    public Task Open_sensor_window_and_confirmation_retranslate_without_new_readings_or_command_changes() => WpfTestThread.Run(async () =>
    {
        var loc = LocalizationService.Current;
        loc.Apply("pt-BR");
        var scheduler = new CountingScheduler();
        var panel = new SensorPanelViewModel(scheduler);
        var sensors = new Window { Content = new SensorPanel { DataContext = panel }, ShowInTaskbar = false, ShowActivated = false };
        const string command = @"C:\Windows\System32\sfc.exe /verifyonly";
        var confirmation = new MaintenanceConfirmDialog(new MaintenanceConfirmationRequest
        {
            Title = "SFC VerifyOnly", Description = "", Effects = "", TypicalDuration = "", CommandText = command,
        }) { ShowInTaskbar = false, ShowActivated = false };
        sensors.Show();
        confirmation.Show();
        try
        {
            panel.SetActive(true);
            await Task.Yield();
            Assert.Equal(1, scheduler.Starts);
            Assert.Contains(Descendants<Button>(sensors), button => Equals("Pausar", button.Content));
            loc.Apply("en-US");
            await Task.Yield();
            Assert.Contains(Descendants<Button>(sensors), button => Equals("Pause", button.Content));
            Assert.Contains(Descendants<Button>(confirmation), button => Equals("Cancel", button.Content));
            Assert.Contains(Descendants<TextBlock>(confirmation), block => block.Text == command);
            Assert.Equal(1, scheduler.Starts);
            var labeled = new MaintenanceConfirmDialog(new MaintenanceConfirmationRequest
            {
                Title = "", Description = "", Effects = "", TypicalDuration = "", CommandText = command, ConfirmLabelKey = "Maintenance.Winsock.Action",
            });
            Assert.Equal("Reset Winsock", ((Button)labeled.FindName("ConfirmButton")).Content);
            labeled.Close();
        }
        finally
        {
            confirmation.Close();
            sensors.Close();
            await panel.CloseAsync();
            loc.Apply("pt-BR");
        }
    });

    private static Dictionary<string, string> ReadResources(string path) => XDocument.Load(path)
        .Root!.Elements("data").ToDictionary(e => (string)e.Attribute("name")!, e => e.Element("value")!.Value);

    private static string[] Arguments(string text) => Regex.Matches(text, @"\{(\d+)(?:[^{}]*)\}")
        .Select(m => m.Groups[1].Value).Order().ToArray();

    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "WinCoreManager.sln")))
        {
            dir = dir.Parent;
        }
        return Path.Combine(dir!.FullName, "src", "WinCoreManager");
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typed)
            {
                yield return typed;
            }
            foreach (var descendant in Descendants<T>(child))
            {
                yield return descendant;
            }
        }
    }

    private sealed class CountingScheduler : ISensorScheduler
    {
        public int Starts { get; private set; }
        public async IAsyncEnumerable<SensorSnapshot> ObserveAsync([EnumeratorCancellation] CancellationToken token)
        {
            Starts++;
            await Task.Delay(Timeout.Infinite, token);
            yield break;
        }
    }

    private sealed class OfflineWinGet : IWinGetService
    {
        public string? ExecutablePath => null;
        public WinGetAvailability? LastDetection => null;
        public Task<WinGetAvailability> DetectAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new WinGetAvailability());
        public Task<WinGetScanResult> ListUpdatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new WinGetScanResult());
        public Task<ProcessRunResult> UpgradePackageAsync(WinGetPackage package, Action<string>? onOutputLine, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
