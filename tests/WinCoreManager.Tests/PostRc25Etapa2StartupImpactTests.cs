using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Startup;
using WinCoreManager.Services.WindowsFeatures;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace WinCoreManager.Tests;

[Collection("StartupStoreTaskSequential")]
public sealed class PostRc25Etapa2StartupImpactTests
{
    private const string TestSid = "S-1-5-21-1000000001-2000000002-3000000003-1001";
    private const string OtherSid = "S-1-5-21-9999999999-8888888888-7777777777-1002";

    [Theory]
    [InlineData(0, 0, StartupImpactLevel.Low)]
    [InlineData(299_999, 0, StartupImpactLevel.Low)]
    [InlineData(300_000, 0, StartupImpactLevel.Medium)]
    [InlineData(0, 299_999, StartupImpactLevel.Low)]
    [InlineData(0, 300_000, StartupImpactLevel.Medium)]
    [InlineData(300_001, 0, StartupImpactLevel.Medium)]
    [InlineData(0, 300_001, StartupImpactLevel.Medium)]
    [InlineData(999_999, 0, StartupImpactLevel.Medium)]
    [InlineData(1_000_000, 0, StartupImpactLevel.Medium)]
    [InlineData(0, 2_999_999, StartupImpactLevel.Medium)]
    [InlineData(0, 3_000_000, StartupImpactLevel.Medium)]
    [InlineData(1_000_001, 0, StartupImpactLevel.High)]
    [InlineData(0, 3_000_001, StartupImpactLevel.High)]
    [InlineData(300_000, 3_000_001, StartupImpactLevel.High)]
    public void Classify_matches_Microsoft_Task_Manager_thresholds(double cpuUs, long diskBytes, StartupImpactLevel expected)
    {
        Assert.Equal(expected, WindowsStartupImpactReader.Classify(cpuUs, diskBytes));
    }

    [Fact]
    public void Reader_measures_low_medium_high_trees_averages_sessions_and_ignores_empty_or_malformed_files()
    {
        var dir = CreateTempDir("sessions");
        try
        {
            // StartupInfo1: 3 apps (Low, Medium, High via child tree) + 1 Store app (Medium).
            WriteWdiXml(Path.Combine(dir, $"{TestSid}_StartupInfo1.xml"), """
                <?xml version="1.0" encoding="UTF-16"?>
                <StartupData IntervalStartMs="15000" IntervalEndMs="105000">
                  <Process Name="C:\Apps\LowApp\low.exe" PID="100" StartedInTraceSec="20.0">
                    <StartTime>2026/12/10:09:00:01.0000000</StartTime>
                    <CommandLine><![CDATA["C:\Apps\LowApp\low.exe"]]></CommandLine>
                    <DiskUsage Units="bytes">12000</DiskUsage>
                    <CpuUsage Units="us">45000</CpuUsage>
                    <ParentPID>10</ParentPID>
                    <ParentStartTime>2026/12/10:08:59:50.0000000</ParentStartTime>
                    <ParentName>explorer.exe</ParentName>
                  </Process>
                  <Process Name="C:\Apps\MedApp\med.exe" PID="200" StartedInTraceSec="22.0">
                    <StartTime>2026/12/10:09:00:02.0000000</StartTime>
                    <CommandLine><![CDATA["C:\Apps\MedApp\med.exe" /silent]]></CommandLine>
                    <DiskUsage Units="bytes">800000</DiskUsage>
                    <CpuUsage Units="us">200000</CpuUsage>
                    <ParentPID>10</ParentPID>
                    <ParentStartTime>2026/12/10:08:59:50.0000000</ParentStartTime>
                    <ParentName>explorer.exe</ParentName>
                  </Process>
                  <Process Name="C:\Apps\Launcher\light.exe" PID="300" StartedInTraceSec="25.0">
                    <StartTime>2026/12/10:09:00:03.0000000</StartTime>
                    <CommandLine><![CDATA["C:\Apps\Launcher\light.exe"]]></CommandLine>
                    <DiskUsage Units="bytes">100000</DiskUsage>
                    <CpuUsage Units="us">50000</CpuUsage>
                    <ParentPID>10</ParentPID>
                    <ParentStartTime>2026/12/10:08:59:50.0000000</ParentStartTime>
                    <ParentName>runonce.exe</ParentName>
                  </Process>
                  <Process Name="C:\Apps\Launcher\5.5\light.exe" PID="301" StartedInTraceSec="26.0">
                    <StartTime>2026/12/10:09:00:04.0000000</StartTime>
                    <CommandLine><![CDATA["C:\Apps\Launcher\5.5\light.exe"]]></CommandLine>
                    <DiskUsage Units="bytes">5000000</DiskUsage>
                    <CpuUsage Units="us">350000</CpuUsage>
                    <ParentPID>300</ParentPID>
                    <ParentStartTime>2026/12/10:09:00:03.0000000</ParentStartTime>
                    <ParentName>light.exe</ParentName>
                  </Process>
                  <Process Name="C:\Program Files\WindowsApps\Contoso.App_1.0_x64__abc\StartupTask\Task.exe" PID="400" StartedInTraceSec="30.0">
                    <StartTime>2026/12/10:09:00:05.0000000</StartTime>
                    <CommandLine><![CDATA["C:\Program Files\WindowsApps\Contoso.App_1.0_x64__abc\StartupTask\Task.exe"]]></CommandLine>
                    <DiskUsage Units="bytes">600000</DiskUsage>
                    <CpuUsage Units="us">400000</CpuUsage>
                    <ParentPID>12</ParentPID>
                    <ParentStartTime>2026/12/10:08:59:51.0000000</ParentStartTime>
                    <ParentName>sihost.exe</ParentName>
                  </Process>
                </StartupData>
                """);

            // StartupInfo2: second session for averaging LowApp and MedApp.
            WriteWdiXml(Path.Combine(dir, $"{TestSid}_StartupInfo2.xml"), """
                <?xml version="1.0" encoding="UTF-16"?>
                <StartupData IntervalStartMs="15000" IntervalEndMs="105000">
                  <Process Name="C:\Apps\LowApp\low.exe" PID="110" StartedInTraceSec="20.0">
                    <StartTime>2026/12/09:09:00:01.0000000</StartTime>
                    <CommandLine><![CDATA["C:\Apps\LowApp\low.exe"]]></CommandLine>
                    <DiskUsage Units="bytes">8000</DiskUsage>
                    <CpuUsage Units="us">55000</CpuUsage>
                    <ParentPID>10</ParentPID>
                    <ParentStartTime>2026/12/09:08:59:50.0000000</ParentStartTime>
                    <ParentName>explorer.exe</ParentName>
                  </Process>
                  <Process Name="C:\Apps\MedApp\med.exe" PID="210" StartedInTraceSec="22.0">
                    <StartTime>2026/12/09:09:00:02.0000000</StartTime>
                    <CommandLine><![CDATA["C:\Apps\MedApp\med.exe" /silent]]></CommandLine>
                    <DiskUsage Units="bytes">400000</DiskUsage>
                    <CpuUsage Units="us">600000</CpuUsage>
                    <ParentPID>10</ParentPID>
                    <ParentStartTime>2026/12/09:08:59:50.0000000</ParentStartTime>
                    <ParentName>explorer.exe</ParentName>
                  </Process>
                </StartupData>
                """);

            // StartupInfo3: empty trace (real Windows behavior observed on fast logon).
            WriteWdiXml(Path.Combine(dir, $"{TestSid}_StartupInfo3.xml"), """
                <?xml version="1.0" encoding="UTF-16"?>
                <StartupData IntervalStartMs="13731" IntervalEndMs="103731">
                  <ReadAheadAnalysisTime>0</ReadAheadAnalysisTime>
                </StartupData>
                """);

            // StartupInfo4: malformed XML — must be skipped safely without affecting valid files.
            File.WriteAllText(Path.Combine(dir, $"{TestSid}_StartupInfo4.xml"), "<StartupData><Process broken");

            // StartupInfo5: DTD attempt — must be prohibited and skipped safely.
            File.WriteAllText(Path.Combine(dir, $"{TestSid}_StartupInfo5.xml"),
                "<?xml version=\"1.0\"?><!DOCTYPE StartupData [<!ENTITY x \"y\">]><StartupData/>");

            var entries = new[]
            {
                MakeEntry("UserRun:LOW", "LowApp", StartupSource.UserRun, StartupStatus.Enabled, @"C:\Apps\LowApp\low.exe"),
                MakeEntry("UserRun:MED", "MedApp", StartupSource.UserRun, StartupStatus.Enabled, @"C:\Apps\MedApp\med.exe", "/silent"),
                MakeEntry("MachineRun32:LIGHT", "Lightshot", StartupSource.MachineRun32, StartupStatus.Enabled, @"C:\Apps\Launcher\light.exe"),
                MakeStoreEntry("Contoso.App_abc", "App", "StartupTask", "Contoso", StartupStatus.Enabled,
                    @"C:\Program Files\WindowsApps\Contoso.App_1.0_x64__abc"),
                MakeEntry("UserRun:MISSING", "Unobserved", StartupSource.UserRun, StartupStatus.Enabled, @"C:\Apps\NewApp\new.exe"),
            };

            var reader = new WindowsStartupImpactReader(dir, () => TestSid);
            var measured = reader.Measure(entries, CancellationToken.None);

            Assert.Equal(StartupImpactLevel.Low, measured["UserRun:LOW"].Level);
            Assert.Equal(2, measured["UserRun:LOW"].SampleCount);
            Assert.Equal(50.0, measured["UserRun:LOW"].AverageCpuMs, precision: 1);
            Assert.Equal(10_000, measured["UserRun:LOW"].AverageDiskBytes);

            Assert.Equal(StartupImpactLevel.Medium, measured["UserRun:MED"].Level);
            Assert.Equal(2, measured["UserRun:MED"].SampleCount);
            Assert.Equal(400.0, measured["UserRun:MED"].AverageCpuMs, precision: 1);
            Assert.Equal(600_000, measured["UserRun:MED"].AverageDiskBytes);

            // Launcher root + child process summed together: 400 ms CPU, 5.1 MB disk -> High.
            Assert.Equal(StartupImpactLevel.High, measured["MachineRun32:LIGHT"].Level);
            Assert.Equal(1, measured["MachineRun32:LIGHT"].SampleCount);
            Assert.Equal(400.0, measured["MachineRun32:LIGHT"].AverageCpuMs, precision: 1);
            Assert.Equal(5_100_000, measured["MachineRun32:LIGHT"].AverageDiskBytes);

            // Store task matched uniquely via PackageIconRoot.
            Assert.Equal(StartupImpactLevel.Medium, measured["store:Contoso.App_abc!App:StartupTask"].Level);

            // Entry with no WDI trace stays absent -> NotMeasured (no artificial estimation).
            Assert.False(measured.ContainsKey("UserRun:MISSING"));
        }
        finally { DeleteTempDir(dir); }
    }

    [Fact]
    public void Reader_enforces_strict_association_no_name_confusion_no_shared_hosts_no_other_user_no_disabled()
    {
        var dir = CreateTempDir("isolation");
        try
        {
            // Current user trace.
            WriteWdiXml(Path.Combine(dir, $"{TestSid}_StartupInfo1.xml"), """
                <?xml version="1.0" encoding="UTF-16"?>
                <StartupData IntervalStartMs="10000" IntervalEndMs="100000">
                  <Process Name="C:\Apps\Alpha\helper.exe" PID="100" StartedInTraceSec="15.0">
                    <StartTime>2026/12/10:09:00:01.0000000</StartTime>
                    <CommandLine><![CDATA["C:\Apps\Alpha\helper.exe"]]></CommandLine>
                    <DiskUsage Units="bytes">4000000</DiskUsage>
                    <CpuUsage Units="us">1500000</CpuUsage>
                    <ParentPID>1</ParentPID>
                    <ParentStartTime>2026/12/10:08:59:50.0000000</ParentStartTime>
                  </Process>
                  <Process Name="C:\Windows\System32\cmd.exe" PID="101" StartedInTraceSec="16.0">
                    <StartTime>2026/12/10:09:00:02.0000000</StartTime>
                    <CommandLine><![CDATA[cmd.exe /c echo hi]]></CommandLine>
                    <DiskUsage Units="bytes">5000000</DiskUsage>
                    <CpuUsage Units="us">2000000</CpuUsage>
                    <ParentPID>1</ParentPID>
                    <ParentStartTime>2026/12/10:08:59:50.0000000</ParentStartTime>
                  </Process>
                  <Process Name="C:\Apps\Dual\tool.exe" PID="102" StartedInTraceSec="17.0">
                    <StartTime>2026/12/10:09:00:03.0000000</StartTime>
                    <CommandLine><![CDATA["C:\Apps\Dual\tool.exe" --mode-a]]></CommandLine>
                    <DiskUsage Units="bytes">100000</DiskUsage>
                    <CpuUsage Units="us">50000</CpuUsage>
                    <ParentPID>1</ParentPID>
                    <ParentStartTime>2026/12/10:08:59:50.0000000</ParentStartTime>
                  </Process>
                  <Process Name="C:\Apps\Dual\tool.exe" PID="103" StartedInTraceSec="18.0">
                    <StartTime>2026/12/10:09:00:04.0000000</StartTime>
                    <CommandLine><![CDATA["C:\Apps\Dual\tool.exe" --mode-b]]></CommandLine>
                    <DiskUsage Units="bytes">5000000</DiskUsage>
                    <CpuUsage Units="us">2000000</CpuUsage>
                    <ParentPID>1</ParentPID>
                    <ParentStartTime>2026/12/10:08:59:50.0000000</ParentStartTime>
                  </Process>
                  <Process Name="C:\Apps\Ambig\dup.exe" PID="104" StartedInTraceSec="19.0">
                    <StartTime>2026/12/10:09:00:05.0000000</StartTime>
                    <CommandLine><![CDATA["C:\Apps\Ambig\dup.exe" --same]]></CommandLine>
                    <DiskUsage Units="bytes">5000000</DiskUsage>
                    <CpuUsage Units="us">2000000</CpuUsage>
                    <ParentPID>1</ParentPID>
                    <ParentStartTime>2026/12/10:08:59:50.0000000</ParentStartTime>
                  </Process>
                  <Process Name="C:\Apps\DisabledApp\old.exe" PID="105" StartedInTraceSec="20.0">
                    <StartTime>2026/12/10:09:00:06.0000000</StartTime>
                    <CommandLine><![CDATA["C:\Apps\DisabledApp\old.exe"]]></CommandLine>
                    <DiskUsage Units="bytes">9000000</DiskUsage>
                    <CpuUsage Units="us">3000000</CpuUsage>
                    <ParentPID>1</ParentPID>
                    <ParentStartTime>2026/12/10:08:59:50.0000000</ParentStartTime>
                  </Process>
                  <Process Name="C:\Program Files\WindowsApps\MultiTask.Pkg_1.0_x64__xyz\app.exe" PID="106" StartedInTraceSec="21.0">
                    <StartTime>2026/12/10:09:00:07.0000000</StartTime>
                    <CommandLine><![CDATA["C:\Program Files\WindowsApps\MultiTask.Pkg_1.0_x64__xyz\app.exe"]]></CommandLine>
                    <DiskUsage Units="bytes">5000000</DiskUsage>
                    <CpuUsage Units="us">2000000</CpuUsage>
                    <ParentPID>1</ParentPID>
                    <ParentStartTime>2026/12/10:08:59:50.0000000</ParentStartTime>
                  </Process>
                </StartupData>
                """);

            // Different user's trace — must NEVER leak into TestSid's measurements.
            WriteWdiXml(Path.Combine(dir, $"{OtherSid}_StartupInfo1.xml"), """
                <?xml version="1.0" encoding="UTF-16"?>
                <StartupData IntervalStartMs="10000" IntervalEndMs="100000">
                  <Process Name="C:\Apps\OtherUser\other.exe" PID="500" StartedInTraceSec="15.0">
                    <StartTime>2026/12/10:09:00:01.0000000</StartTime>
                    <CommandLine><![CDATA["C:\Apps\OtherUser\other.exe"]]></CommandLine>
                    <DiskUsage Units="bytes">9000000</DiskUsage>
                    <CpuUsage Units="us">4000000</CpuUsage>
                    <ParentPID>1</ParentPID>
                    <ParentStartTime>2026/12/10:08:59:50.0000000</ParentStartTime>
                  </Process>
                </StartupData>
                """);

            var entries = new[]
            {
                // Different folder, same filename helper.exe -> MUST NOT match C:\Apps\Alpha\helper.exe!
                MakeEntry("UserRun:BETA_HELPER", "Beta Helper", StartupSource.UserRun, StartupStatus.Enabled, @"C:\Apps\Beta\helper.exe"),
                // Shared host cmd.exe -> MUST NOT match!
                MakeEntry("UserRun:CMD", "Script", StartupSource.UserRun, StartupStatus.Enabled, @"C:\Windows\System32\cmd.exe", "/c echo hi"),
                // Two enabled entries for the same executable with distinct arguments -> disambiguated accurately!
                MakeEntry("UserRun:DUAL_A", "Dual A", StartupSource.UserRun, StartupStatus.Enabled, @"C:\Apps\Dual\tool.exe", "--mode-a"),
                MakeEntry("UserFolder:DUAL_B", "Dual B", StartupSource.UserFolder, StartupStatus.Enabled, @"C:\Apps\Dual\tool.exe", "--mode-b"),
                // Two enabled entries for the same executable with identical arguments -> ambiguous -> both NotMeasured!
                MakeEntry("UserRun:AMBIG_1", "Ambig 1", StartupSource.UserRun, StartupStatus.Enabled, @"C:\Apps\Ambig\dup.exe", "--same"),
                MakeEntry("MachineRun64:AMBIG_2", "Ambig 2", StartupSource.MachineRun64, StartupStatus.Enabled, @"C:\Apps\Ambig\dup.exe", "--same"),
                // Currently disabled entry present in historical trace -> MUST stay NotMeasured!
                MakeEntry("UserRun:DISABLED_OLD", "Disabled Old", StartupSource.UserRun, StartupStatus.Disabled, @"C:\Apps\DisabledApp\old.exe"),
                // Unknown status entry -> MUST stay NotMeasured!
                MakeEntry("UserRun:UNKNOWN_ALPHA", "Unknown Alpha", StartupSource.UserRun, StartupStatus.Unknown, @"C:\Apps\Alpha\helper.exe"),
                // Two enabled Store tasks in the SAME package root -> ambiguous -> both NotMeasured!
                MakeStoreEntry("MultiTask.Pkg_xyz", "App", "TaskA", "Multi A", StartupStatus.Enabled,
                    @"C:\Program Files\WindowsApps\MultiTask.Pkg_1.0_x64__xyz"),
                MakeStoreEntry("MultiTask.Pkg_xyz", "App", "TaskB", "Multi B", StartupStatus.Enabled,
                    @"C:\Program Files\WindowsApps\MultiTask.Pkg_1.0_x64__xyz"),
                // Entry whose trace belongs to OtherSid -> MUST NOT match!
                MakeEntry("UserRun:OTHER_USER", "Other User App", StartupSource.UserRun, StartupStatus.Enabled, @"C:\Apps\OtherUser\other.exe"),
            };

            var reader = new WindowsStartupImpactReader(dir, () => TestSid);
            var measured = reader.Measure(entries, CancellationToken.None);

            Assert.False(measured.ContainsKey("UserRun:BETA_HELPER"));
            Assert.False(measured.ContainsKey("UserRun:CMD"));
            Assert.Equal(StartupImpactLevel.Low, measured["UserRun:DUAL_A"].Level);
            Assert.Equal(StartupImpactLevel.High, measured["UserFolder:DUAL_B"].Level);
            Assert.False(measured.ContainsKey("UserRun:AMBIG_1"));
            Assert.False(measured.ContainsKey("MachineRun64:AMBIG_2"));
            Assert.False(measured.ContainsKey("UserRun:DISABLED_OLD"));
            Assert.False(measured.ContainsKey("UserRun:UNKNOWN_ALPHA"));
            Assert.False(measured.ContainsKey("store:MultiTask.Pkg_xyz!App:TaskA"));
            Assert.False(measured.ContainsKey("store:MultiTask.Pkg_xyz!App:TaskB"));
            Assert.False(measured.ContainsKey("UserRun:OTHER_USER"));
        }
        finally { DeleteTempDir(dir); }
    }

    [Fact]
    public async Task Inventory_refresh_enriches_entries_without_warnings_and_updates_when_state_changes()
    {
        var dir = CreateTempDir("refresh");
        try
        {
            var appExe = @"C:\Apps\EdgeLike\browser.exe";
            var source = new MutableSource([
                MakeEntry("UserRun:BROWSER", "Browser", StartupSource.UserRun, StartupStatus.Enabled, appExe),
                MakeEntry("UserRun:STEAM", "Steam", StartupSource.UserRun, StartupStatus.Enabled, @"C:\Apps\Steam\steam.exe"),
            ]);

            var reader = new WindowsStartupImpactReader(dir, () => TestSid);
            var inventory = new StartupInventory([source], reader);

            // Initially no WDI files -> all NotMeasured, zero warnings, no artificial classification even for "Steam".
            var first = await inventory.LoadAsync(CancellationToken.None);
            Assert.Empty(first.Warnings);
            Assert.All(first.Entries, entry => Assert.Null(entry.Impact));

            // WDI file appears -> Browser measured as High, Steam still NotMeasured.
            WriteWdiXml(Path.Combine(dir, $"{TestSid}_StartupInfo1.xml"), $"""
                <?xml version="1.0" encoding="UTF-16"?>
                <StartupData IntervalStartMs="10000" IntervalEndMs="100000">
                  <Process Name="{appExe}" PID="900" StartedInTraceSec="18.0">
                    <StartTime>2026/12/10:09:00:01.0000000</StartTime>
                    <CommandLine><![CDATA["{appExe}"]]></CommandLine>
                    <DiskUsage Units="bytes">12500000</DiskUsage>
                    <CpuUsage Units="us">1850000</CpuUsage>
                    <ParentPID>1</ParentPID>
                    <ParentStartTime>2026/12/10:08:59:50.0000000</ParentStartTime>
                  </Process>
                </StartupData>
                """);

            var second = await inventory.LoadAsync(CancellationToken.None);
            Assert.Empty(second.Warnings);
            var browser = Assert.Single(second.Entries, e => e.Id == "UserRun:BROWSER");
            var steam = Assert.Single(second.Entries, e => e.Id == "UserRun:STEAM");
            Assert.Equal(StartupImpactLevel.High, browser.Impact?.Level);
            Assert.Null(steam.Impact);

            // After disabling Browser, refresh returns Impact = null (NotMeasured).
            source.Entries[0] = source.Entries[0] with { Status = StartupStatus.Disabled };
            var third = await inventory.LoadAsync(CancellationToken.None);
            Assert.Null(Assert.Single(third.Entries, e => e.Id == "UserRun:BROWSER").Impact);
        }
        finally { DeleteTempDir(dir); }
    }

    [Fact]
    public void Reader_performance_stays_lightweight_across_five_full_startup_traces()
    {
        var dir = CreateTempDir("perf");
        try
        {
            var entries = new List<StartupEntry>();
            for (var app = 1; app <= 50; app++)
                entries.Add(MakeEntry($"UserRun:APP{app}", $"App {app}", StartupSource.UserRun, StartupStatus.Enabled, $@"C:\Apps\App{app}\app{app}.exe"));

            for (var file = 1; file <= 5; file++)
            {
                var processes = string.Join(Environment.NewLine, Enumerable.Range(1, 35).Select(i => $"""
                      <Process Name="C:\Apps\App{i}\app{i}.exe" PID="{1000 + i}" StartedInTraceSec="{10 + i}.0">
                        <StartTime>2026/12/0{file}:09:00:{i:D2}.0000000</StartTime>
                        <CommandLine><![CDATA["C:\Apps\App{i}\app{i}.exe"]]></CommandLine>
                        <DiskUsage Units="bytes">{i * 150_000}</DiskUsage>
                        <CpuUsage Units="us">{i * 40_000}</CpuUsage>
                        <ParentPID>10</ParentPID>
                        <ParentStartTime>2026/12/0{file}:08:59:50.0000000</ParentStartTime>
                      </Process>
                    """));
                WriteWdiXml(Path.Combine(dir, $"{TestSid}_StartupInfo{file}.xml"),
                    $"<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n<StartupData IntervalStartMs=\"10000\" IntervalEndMs=\"100000\">\n{processes}\n</StartupData>");
            }

            var reader = new WindowsStartupImpactReader(dir, () => TestSid);
            var sw = Stopwatch.StartNew();
            var measured = reader.Measure(entries, CancellationToken.None);
            sw.Stop();

            Assert.Equal(35, measured.Count);
            Assert.True(sw.ElapsedMilliseconds < 500, $"Expected fast WDI read (<500 ms), actual: {sw.ElapsedMilliseconds} ms");
        }
        finally { DeleteTempDir(dir); }
    }

    [Fact]
    public void Default_reader_handles_real_windows_wdi_path_without_elevation_or_throwing()
    {
        var reader = new WindowsStartupImpactReader();
        var entries = new[]
        {
            MakeEntry("MachineRun64:SECURITYHEALTH", "SecurityHealth", StartupSource.MachineRun64, StartupStatus.Enabled,
                @"C:\Windows\System32\SecurityHealthSystray.exe"),
            MakeEntry("UserRun:NONEXISTENT_TEST", "NonExistent", StartupSource.UserRun, StartupStatus.Enabled,
                @"C:\NonExistent\WinCoreImpactProbe_NeverMatches.exe"),
        };

        var measured = reader.Measure(entries, CancellationToken.None);
        Assert.False(measured.ContainsKey("UserRun:NONEXISTENT_TEST"));
        if (measured.TryGetValue("MachineRun64:SECURITYHEALTH", out var health))
        {
            Assert.NotEqual(StartupImpactLevel.NotMeasured, health.Level);
            Assert.True(health.SampleCount is >= 1 and <= 5);
        }
    }

    [Theory]
    [InlineData("pt-BR", AppTheme.Dark, "Baixo", "Médio", "Alto", "Não medido")]
    [InlineData("pt-BR", AppTheme.Light, "Baixo", "Médio", "Alto", "Não medido")]
    [InlineData("en-US", AppTheme.Dark, "Low", "Medium", "High", "Not measured")]
    [InlineData("en-US", AppTheme.Light, "Low", "Medium", "High", "Not measured")]
    public Task StartupPage_renders_localized_impacts_tooltips_and_severity_sort_order(
        string language, AppTheme theme, string lowLabel, string mediumLabel, string highLabel, string unknownLabel) =>
        WpfTestThread.Run(async () =>
        {
            var previousLanguage = LocalizationService.Current.Culture.Name;
            var themes = new ThemeService(new StubSettingsService(), Application.Current);
            LocalizationService.Current.Apply(language);
            themes.Apply(theme);

            var entries = BuildImpactShowcaseEntries();
            var vm = new StartupViewModel(new StaticInventory(entries), new NoOpChanges(), new AutoConfirm(), new NoOpExternal(), new StubTools());
            await vm.RefreshCommand.ExecuteAsync(null);

            // Severity sort order: NotMeasured (0) < Low (1) < Medium (2) < High (3).
            var highRow = vm.Rows.Single(r => r.Name == "WavesLocalServer");
            var medRow = vm.Rows.Single(r => r.Name == "IJNetworkScannerSelectorEX2");
            var lowRow = vm.Rows.Single(r => r.Name == "Canon PRINT");
            var unknownRow = vm.Rows.Single(r => r.Name == "Claude");

            Assert.True(unknownRow.ImpactSortOrder < lowRow.ImpactSortOrder);
            Assert.True(lowRow.ImpactSortOrder < medRow.ImpactSortOrder);
            Assert.True(medRow.ImpactSortOrder < highRow.ImpactSortOrder);

            var culture = CultureInfo.GetCultureInfo(language);
            var highTooltip = PresentationText.Translate(highRow.ImpactTooltip, culture);
            var lowTooltip = PresentationText.Translate(lowRow.ImpactTooltip, culture);
            var unknownTooltip = PresentationText.Translate(unknownRow.ImpactTooltip, culture);

            if (language == "en-US")
            {
                Assert.Contains("Measured by Windows (WDI · 4 startups)", highTooltip);
                Assert.Contains("2,719 ms CPU", highTooltip);
                Assert.Contains("13.1 MB disk", highTooltip);
                Assert.Contains("Measured by Windows (WDI · 1 startup)", lowTooltip);
                Assert.Contains("No measurement available in Windows startup diagnostics (WDI)", unknownTooltip);
            }
            else
            {
                Assert.Contains("Medição do Windows (WDI · 4 inicializações)", highTooltip);
                Assert.Contains("2.719 ms de CPU", highTooltip);
                Assert.Contains("13,1 MB de disco", highTooltip);
                Assert.Contains("Medição do Windows (WDI · 1 inicialização)", lowTooltip);
                Assert.Contains("Sem medição disponível nos registros de inicialização do Windows (WDI)", unknownTooltip);
            }

            var page = new StartupPage { DataContext = vm };
            var window = new Window
            {
                Width = 1220,
                Height = 840,
                ShowInTaskbar = false,
                ShowActivated = false,
                Opacity = 0,
                Content = page,
            };
            window.Show();
            try
            {
                window.UpdateLayout();
                var grid = Assert.IsType<DataGrid>(page.FindName("StartupGrid"));
                var impactColumn = Assert.IsType<DataGridTemplateColumn>(page.FindName("ImpactColumn"));
                Assert.Equal("ImpactSortOrder", impactColumn.SortMemberPath);
                Assert.True(impactColumn.CanUserSort);

                var texts = StartupPresentationTests.Descendants<TextBlock>(grid)
                    .Where(tb => tb.IsVisible)
                    .Select(tb => tb.Text)
                    .ToArray();
                Assert.Contains(lowLabel, texts);
                Assert.Contains(mediumLabel, texts);
                Assert.Contains(highLabel, texts);
                Assert.Contains(unknownLabel, texts);

                // Existing controls, switches, counters, search, and filters remain intact.
                Assert.Equal(entries.Count, vm.TotalCount);
                Assert.Contains(StartupPresentationTests.Descendants<CheckBox>(grid), cb => cb.IsVisible && cb.IsEnabled);
            }
            finally
            {
                window.Close();
                LocalizationService.Current.Apply(previousLanguage);
                themes.Apply(AppTheme.Light);
            }
        });

    [Fact]
    public Task Capture_etapa2_visual_evidence_when_explicitly_enabled() => WpfTestThread.Run(async () =>
    {
        var outputDir = Environment.GetEnvironmentVariable("WINCORE_CAPTURE_ETAPA2_EVIDENCE");
        if (string.IsNullOrWhiteSpace(outputDir)) return;
        Directory.CreateDirectory(outputDir);

        var previousLanguage = LocalizationService.Current.Culture.Name;
        var themes = new ThemeService(new StubSettingsService(), Application.Current);
        try
        {
            await RenderAsync(outputDir, "05-after-ptBR-dark.png", "pt-BR", AppTheme.Dark, selectName: "WavesLocalServer");
            await RenderAsync(outputDir, "06-after-ptBR-light.png", "pt-BR", AppTheme.Light, selectName: "IJNetworkScannerSelectorEX2");
            await RenderAsync(outputDir, "07-after-enUS-dark.png", "en-US", AppTheme.Dark, selectName: "WavesLocalServer");
            await RenderAsync(outputDir, "08-after-enUS-light.png", "en-US", AppTheme.Light, selectName: "Canon PRINT");
        }
        finally
        {
            LocalizationService.Current.Apply(previousLanguage);
            themes.Apply(AppTheme.Light);
        }

        async Task RenderAsync(string dir, string fileName, string language, AppTheme theme, string? selectName)
        {
            LocalizationService.Current.Apply(language);
            themes.Apply(theme);

            var vm = new StartupViewModel(new StaticInventory(BuildImpactShowcaseEntries()), new NoOpChanges(),
                new AutoConfirm(), new NoOpExternal(), new StubTools());
            await vm.RefreshCommand.ExecuteAsync(null);
            if (selectName is not null)
                vm.SelectedRow = vm.Rows.FirstOrDefault(r => r.Name == selectName);

            var page = new StartupPage { DataContext = vm };
            var surface = new Border
            {
                Background = (Brush)Application.Current.Resources["WindowBgBrush"],
                Child = page,
            };
            var window = new Window
            {
                Width = 1220,
                Height = 840,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                Left = -2400,
                Top = 0,
                Content = surface,
                Background = (Brush)Application.Current.Resources["WindowBgBrush"],
            };
            window.Show();
            try
            {
                window.UpdateLayout();
                await window.Dispatcher.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.Render);
                await Task.Delay(80);
                window.UpdateLayout();

                var width = Math.Max(1, (int)Math.Ceiling(surface.ActualWidth));
                var height = Math.Max(1, (int)Math.Ceiling(surface.ActualHeight));
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(surface);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                await using var stream = File.Create(Path.Combine(dir, fileName));
                encoder.Save(stream);
            }
            finally { window.Close(); }
        }
    });

    private static List<StartupEntry> BuildImpactShowcaseEntries() =>
    [
        new("UserRun:EDGE", "Microsoft Edge", "Microsoft Corporation", StartupSource.UserRun, StartupStatus.Enabled,
            "HKCU Run · MicrosoftEdgeAutoLaunch", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", "--no-startup-window", null,
            Protection: null, Fingerprint: "fp-edge")
        {
            Impact = new(StartupImpactLevel.High, 1930.6, 19_800_000, 4),
        },
        new("CommonFolder:WAVESLOCALSERVER.LNK", "WavesLocalServer", "Waves Audio Ltd.", StartupSource.CommonFolder, StartupStatus.Enabled,
            @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Startup\WavesLocalServer.lnk",
            @"C:\ProgramData\Waves Audio\WavesLocalServer\WavesLocalServer.exe", null, null,
            Protection: null, Fingerprint: "fp-waves")
        {
            RequiresElevation = true,
            Impact = new(StartupImpactLevel.High, 2719.1, 13_100_000, 4),
        },
        new("MachineRun32:IJNETWORKSCANNERSELECTOREX2", "IJNetworkScannerSelectorEX2", "CANON INC.", StartupSource.MachineRun32, StartupStatus.Enabled,
            "HKLM Run (32 bits) · IJNetworkScannerSelectorEX2", @"C:\Program Files (x86)\Canon\IJ Network Scanner Selector EX2\CNMNSST2.exe", "/FORCE", null,
            Protection: null, Fingerprint: "fp-canon-ij")
        {
            RequiresElevation = true,
            Impact = new(StartupImpactLevel.Medium, 110.7, 579_300, 4),
        },
        MakeStoreEntry("34791E63.CanonInkjetSmartConnect_6e5tt8cgb93ep", "App", "CanonPRINT", "Canon PRINT", StartupStatus.Enabled,
            @"C:\Program Files\WindowsApps\34791E63.CanonInkjetSmartConnect_2.0.6.0_x64__6e5tt8cgb93ep") with
        {
            Impact = new(StartupImpactLevel.Low, 64.8, 109_000, 1),
        },
        MakeStoreEntry("Claude_pzs8sxrjxfjjc", "Claude", "ClaudeStartup", "Claude", StartupStatus.Disabled, null),
        new("MachineRun64:SECURITYHEALTH", "SecurityHealth", "Microsoft Corporation", StartupSource.MachineRun64, StartupStatus.Enabled,
            "HKLM Run (64 bits) · SecurityHealth", @"C:\Windows\System32\SecurityHealthSystray.exe", null, null,
            Protection: LocalizationService.Source("Message.TheEntryIsAssociatedWithSecurityAuthenticationOr"), Fingerprint: "fp-sec")
        {
            Impact = new(StartupImpactLevel.Low, 22.9, 152_600, 4),
        },
        new("UserRun:IDMAN", "IDMan", "Tonec Inc.", StartupSource.UserRun, StartupStatus.Enabled,
            "HKCU Run · IDMan", @"C:\Program Files (x86)\Internet Download Manager\IDMan.exe", "/onboot", null,
            Protection: null, Fingerprint: "fp-idman")
        {
            Impact = new(StartupImpactLevel.Medium, 406.6, 2_000_000, 4),
        },
        new("UserRun:MOZILLA-FIREFOX", "Mozilla-Firefox-308046B0AF4A39CB", "Mozilla Corporation", StartupSource.UserRun, StartupStatus.Disabled,
            "HKCU Run · Mozilla-Firefox-308046B0AF4A39CB", @"C:\Program Files\Mozilla Firefox\firefox.exe", "-os-autostart", null,
            Protection: null, Fingerprint: "fp-firefox"),
    ];

    private static StartupEntry MakeEntry(string id, string name, StartupSource source, StartupStatus status, string filePath, string? args = null) =>
        new(id, name, "Vendor", source, status, $"{source} · {name}", filePath, args, null, Fingerprint: "fp-" + id);

    private static StartupEntry MakeStoreEntry(string family, string appId, string taskId, string displayName, StartupStatus status, string? packageRoot) =>
        new($"store:{family}!{appId}:{taskId}", displayName, null, StartupSource.StoreTask, status, family, null, null, null,
            Fingerprint: status == StartupStatus.Enabled ? "store:2" : "store:1")
        {
            PackageIconRoot = packageRoot,
        };

    private static void WriteWdiXml(string path, string content) =>
        File.WriteAllText(path, content, Encoding.Unicode);

    private static string CreateTempDir(string prefix)
    {
        var dir = Path.Combine(Path.GetTempPath(), "WinCorePostRc25Etapa2Tests", $"{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void DeleteTempDir(string path)
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); return; }
            catch (IOException) when (attempt < 5) { Thread.Sleep(100); }
        }
    }

    private sealed class MutableSource(List<StartupEntry> entries) : IStartupSource
    {
        public List<StartupEntry> Entries { get; } = entries;
        public string Label => "TestSource";
        public void Read(List<StartupEntry> target, List<string> warnings, CancellationToken token) => target.AddRange(Entries);
    }

    private sealed class StaticInventory(IReadOnlyList<StartupEntry> entries) : IStartupInventory
    {
        public Task<StartupInventoryResult> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new StartupInventoryResult(entries, []));
    }

    private sealed class NoOpChanges : IStartupChanges
    {
        public Task<StartupChangeResult> SetEnabledAsync(StartupEntry expected, bool enabled, CancellationToken token) =>
            Task.FromResult(new StartupChangeResult(StartupChangeStatus.Applied, "ok"));
    }

    private sealed class AutoConfirm : IStartupConfirmation
    {
        public bool Confirm(string name, bool enable) => true;
        public bool ConfirmBatch(IReadOnlyList<StartupIntent> intents) => true;
    }

    private sealed class NoOpExternal : IExternalNavigation
    {
        public bool OpenWeb(Uri uri) => true;
        public bool OpenFileLocation(string path) => true;
    }

    private sealed class StubTools : IWindowsTools
    {
        public bool IsAvailable(WindowsTool tool) => true;
        public WindowsActionResult Open(WindowsTool tool, string? driveRoot = null) => new(true, "opened");
    }

    private sealed class StubSettingsService : ISettingsService
    {
        public AppSettings Settings { get; } = new();
        public string DataDirectory => "";
        public string HistoryDatabasePath => "";
        public void Load() { }
        public void Save() { }
    }
}
