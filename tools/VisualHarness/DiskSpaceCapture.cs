using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using WinCoreManager.Localization;
using WinCoreManager.Services.DiskSpace;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task CaptureDiskSpace(Window owner, string output, string tag, double scale)
    {
        await Settle(500);
        var open = (Button)Descendant<CleanupPage>(owner).FindName("AnalyzeSpaceButton");
        Shot((FrameworkElement)owner.Content, Path.Combine(output, $"{tag}-01-limpeza.png"), scale);
        var modal = new TaskCompletionSource();
        _ = owner.Dispatcher.BeginInvoke(new Action(async () =>
        {
            var configuration = owner.OwnedWindows.OfType<DiskAnalysisDialog>().Single();
            try
            {
                await WaitFor(() => Control<Button>(configuration, "Begin").IsEnabled);
                Shot((FrameworkElement)configuration.Content, Path.Combine(output, $"{tag}-02-configuracao.png"), scale);
                modal.SetResult();
            }
            catch (Exception exception) { modal.SetException(exception); }
            finally { configuration.Close(); }
        }));
        open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await modal.Task;

        const long GiB = 1024L * 1024 * 1024;
        var drive = new DiskVolume(@"C:\", "Windows", "synthetic-c", 512 * GiB, 196 * GiB);
        var target = new DiskScanTarget(drive);
        var request = new DiskAnalysisOptions([target], true, true);
        var result = DiskResult(drive);
        var firstFolder = result.Root.Children[0];
        var firstFile = result.Largest[0];
        var secondFile = result.Largest[1];
        var duplicated = secondFile with { Name = "archive-copy.zip" };
        using var step = new AutoResetEvent(false);
        var window = new DiskSpaceWindow(request, (_, report, token) =>
        {
            report(new(target, 1, 1, 18214, 1460, 84 * GiB, TimeSpan.FromSeconds(2),
                [new(firstFile.Path, firstFile.LogicalBytes), new(secondFile.Path, secondFile.LogicalBytes)],
                [new(firstFolder.Path, firstFolder.LogicalBytes)]));
            WaitHandle.WaitAny([step, token.WaitHandle], TimeSpan.FromSeconds(12));
            token.ThrowIfCancellationRequested();
            return new([result], [], true,
                new([new(secondFile.LogicalBytes, [new(drive, secondFile), new(drive, duplicated)])], 12, 1, 0),
                TimeSpan.FromSeconds(8));
        })
        {
            Owner = owner,
            Width = double.Parse(Args.GetValueOrDefault("disk-width", "1040"), CultureInfo.InvariantCulture),
            Height = double.Parse(Args.GetValueOrDefault("disk-height", "680"), CultureInfo.InvariantCulture),
        };

        window.Show();
        try
        {
            await WaitFor(() => Control<ItemsControl>(window, "PreviewFiles").Items.Count > 0);
            await Settle(200);
            Save("03-previa");
            step.Set();
            await WaitFor(() => Control<Grid>(window, "ResultArea").IsVisible);
            await Settle(200);
            Save("04-visao-geral");
            var tabs = Control<TabControl>(window, "ResultTabs");
            foreach (var (index, name) in new[] { (1, "05-pastas"), (2, "06-arquivos"), (3, "07-duplicados") })
            {
                tabs.SelectedIndex = index;
                await Settle(200);
                Save(name);
            }
        }
        finally { window.Close(); }

        static T Control<T>(Window dialog, string name) => (T)dialog.FindName(name);
        void Save(string suffix) => Shot((FrameworkElement)window.Content, Path.Combine(output, $"{tag}-{suffix}.png"), scale);
    }

    private static async Task CaptureRc20DiskSpace(Window owner, string output, string tag, double scale)
    {
        const long GB = 1_000_000_000;
        var drive = new DiskVolume(@"C:\", "Fixture", "synthetic-c", 512 * GB, 196 * GB);
        var target = new DiskScanTarget(drive);
        var partial = DiskResult(drive);
        var complete = DiskResult(drive, partial: false);
        var first = complete.Largest[0];
        var folder = complete.Root.Children[0];
        using var step = new AutoResetEvent(false);
        var runs = 0;
        var window = new DiskSpaceWindow(new([target], true, false), (_, report, token) =>
        {
            var run = ++runs;
            if (run == 1)
            {
                report(Progress(1));
                Advance();
                report(Progress(6));
                Advance();
            }
            if (run != 2)
            {
                for (var i = 0; i <= 2; i++)
                    report(Progress(7 + i, new(i * 10, 100)));
                Advance();
            }
            var result = run == 1 ? complete : partial;
            return new([result], [], true, null, TimeSpan.FromSeconds(10));

            DiskAnalysisProgress Progress(int seconds, DiskEtaWork? work = null) =>
                new(target, 1, 1, 18_214, 1460, 84 * GB, TimeSpan.FromSeconds(seconds),
                    [new(first.Path, first.LogicalBytes)], [new(folder.Path, folder.LogicalBytes)]) { EtaWork = work };

            void Advance()
            {
                if (WaitHandle.WaitAny([step, token.WaitHandle], TimeSpan.FromSeconds(15)) == WaitHandle.WaitTimeout)
                    throw new IOException("The visual harness did not advance the synthetic scan.");
                token.ThrowIfCancellationRequested();
            }
        }) { Owner = owner };
        SetDiskCaptureSize(window);

        var estimate = DiskControl<Run>(window, "EtaValue");
        var results = DiskControl<Grid>(window, "ResultArea");
        var refresh = DiskControl<Button>(window, "RefreshButton");
        window.Show();
        try
        {
            await WaitFor(() => DiskControl<ItemsControl>(window, "PreviewFiles").Items.Count > 0);
            Save("01-calculando");
            step.Set();
            await WaitFor(() => estimate.Text == LocalizationService.Current["DiskSpace.EtaUnavailable"]);
            Save("02-indisponivel");
            step.Set();
            await WaitFor(() => estimate.Text == "00:00:08");
            Save("03-estimativa");

            step.Set();
            await WaitFor(() => results.IsVisible && refresh.IsEnabled);
            Save("04-concluida");
            var overview = DiskControl<ScrollViewer>(window, "OverviewScroll");
            var map = DiskControl<FrameworkElement>(window, "MapViewport");
            void RevealMap()
            {
                window.UpdateLayout();
                var top = map.TranslatePoint(new Point(), overview).Y;
                if (top < 0 || top + map.ActualHeight > overview.ViewportHeight)
                    overview.ScrollToVerticalOffset(overview.VerticalOffset + top);
            }

            RevealMap();
            await Settle(100);
            Save("05-mapa-raiz");
            var canvas = DiskControl<Canvas>(window, "SpaceMap");
            var folderTile = canvas.Children.OfType<Button>().First(button => ((DiskMapItem)button.Tag).Folder is not null);
            Click(folderTile);
            RevealMap();
            await Settle(100);
            Save("06-mapa-pasta");

            Click(refresh);
            await WaitFor(() => results.IsVisible && refresh.IsEnabled);
            overview.ScrollToTop();
            await Settle(100);
            Save("07-parcial");

            Click(refresh);
            await WaitFor(() => estimate.Text == "00:00:08");
            Click(DiskControl<Button>(window, "CancelButton"));
            await WaitFor(() => refresh.IsEnabled && !results.IsVisible);
            Save("08-cancelada");
        }
        finally { window.Close(); }

        void Save(string suffix) => SaveDiskCapture(window, output, tag, scale, suffix);
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task CaptureRealDiskSpace(Window owner, string folder, string output, string tag, double scale)
    {
        var path = Path.GetFullPath(folder);
        var volume = new DiskVolumeCatalog().Find(Path.GetPathRoot(path)!)
            ?? throw new IOException("The test folder must be on a fixed local drive.");
        var samples = new List<DiskAnalysisProgress>();
        var engine = new DiskAnalysis();
        DiskAnalysisResult? completed = null;
        var window = new DiskSpaceWindow(new([new(volume, path)], false, true), (options, report, token) =>
            completed = engine.Scan(options, progress =>
            {
                samples.Add(progress);
                report(progress);
            }, token)) { Owner = owner };
        SetDiskCaptureSize(window);
        window.Show();
        try
        {
            var progress = DiskControl<ProgressBar>(window, "ScanProgress");
            var estimate = DiskControl<Run>(window, "EtaValue");
            await WaitFor(() => progress.IsVisible || DiskControl<Grid>(window, "ResultArea").IsVisible);
            var capturedEstimate = "";
            for (var poll = 0; progress.IsVisible && poll < 800; poll++)
            {
                if (capturedEstimate.Length == 0 && estimate.Text.Contains(':'))
                {
                    capturedEstimate = estimate.Text;
                    SaveDiskCapture(window, output, tag, scale, "estimativa");
                }
                await Settle(75);
            }

            if (progress.IsVisible || completed is not { Volumes.Count: 1, Duplicates: { } duplicates }
                || !DiskControl<Grid>(window, "ResultArea").IsVisible)
                throw new IOException("The read-only scan did not complete successfully.");

            SaveDiskCapture(window, output, tag, scale, "concluida");
            var counts = completed.Volumes[0].Progress;
            File.WriteAllLines(Path.Combine(output, $"{tag}-resultado.txt"),
            [
                $"files={counts.Files}", $"folders={counts.Directories}", $"logicalBytes={counts.LogicalBytes}",
                $"partial={counts.Partial}", $"durationMs={completed.Duration.TotalMilliseconds:F0}",
                $"hashWorkSamples={samples.Count(sample => sample.HashTotal.HasValue && sample.EtaWork.HasValue)}",
                $"duplicateGroups={duplicates.Groups.Count}", $"unavailableCandidates={duplicates.Inaccessible}",
                $"displayedEstimate={capturedEstimate}",
            ]);
        }
        finally { window.Close(); }
    }

    private static T DiskControl<T>(Window dialog, string name) => (T)dialog.FindName(name);

    private static void SetDiskCaptureSize(Window window)
    {
        if (Args.TryGetValue("disk-width", out var width))
            window.Width = double.Parse(width, CultureInfo.InvariantCulture);
        if (Args.TryGetValue("disk-height", out var height))
            window.Height = double.Parse(height, CultureInfo.InvariantCulture);
    }

    private static void SaveDiskCapture(Window window, string output, string tag, double scale, string suffix) =>
        Shot((FrameworkElement)window.Content, Path.Combine(output, $"{tag}-{suffix}.png"), scale);

    private static DiskScanResult DiskResult(DiskVolume volume, bool partial = true)
    {
        const long GiB = 1024L * 1024 * 1024;
        var root = new DiskDirectory(volume.Root, null) { LogicalBytes = 268 * GiB, AllocatedBytes = 232 * GiB, FileCount = 73182 };
        var users = Folder(root, "Users", 114, 22568);
        Folder(users, "Projects", 71, 5836);
        Folder(users, "Documents", 17, 8506);
        Folder(users, "Pictures", 12, 7619);
        var games = Folder(root, "Games", 53, 12803);
        Folder(root, "Windows", 40, 18913);
        Folder(root, "Program Files", 20, 12215);
        var archives = Folder(root, "Archive", 15, 1035);
        Folder(root, "ProgramData", 8, 5168);
        if (partial)
            Folder(root, "System Volume Information", 0, 0).Inaccessible = true;

        var date = new DateTime(2026, 11, 10, 10, 30, 0, DateTimeKind.Local).ToFileTime();
        DiskFile[] largest =
        [
            new(root, "workspace-disk.vhdx", 11 * GiB, 8 * GiB, date),
            new(archives, "archive-2026.zip", 8 * GiB, 8 * GiB, date),
            new(users, "media-backup.zip", 7 * GiB, 7 * GiB, date),
            new(root, "system-report.img", 4 * GiB, 3 * GiB, date),
            new(games, "resources.pak", 3 * GiB, 3 * GiB, date),
            new(archives, "release-symbols.zip", 2 * GiB, 2 * GiB, date),
            .. Enumerable.Range(1, 124).Select(index => new DiskFile(games, $"asset-{index:000}.pak",
                (130 - index) * 1024L * 1024, (130 - index) * 1024L * 1024, date)),
        ];
        return new(volume, root, largest, new(root.FileCount, 8937, partial ? 17 : 0, partial ? 48 : 0, 32, 0, 0,
            root.LogicalBytes, root.AllocatedBytes, TimeSpan.FromSeconds(28)))
        {
            LargestFolders = root.Children.OrderByDescending(folder => folder.LogicalBytes).ToArray()
        };

        DiskDirectory Folder(DiskDirectory parent, string name, long gib, long files)
        {
            var folder = parent.Add(name);
            folder.LogicalBytes = gib * GiB;
            folder.FileCount = files;
            return folder;
        }
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var retry = 0; !condition(); retry++)
        {
            if (retry == 80)
                throw new TimeoutException("The disk space window did not reach the expected state.");
            await Settle(50);
        }
    }

    private static T Descendant<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
                return match;
            if (Descendant<T>(child) is { } descendant)
                return descendant;
        }
        return null!;
    }
}
