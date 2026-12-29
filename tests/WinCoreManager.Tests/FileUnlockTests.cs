using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using WinCoreManager.Services.ProcessMonitor;
using WinCoreManager.Services.Tools;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.Tests;

/// <summary>Only disposable files in a folder of the test are ever changed. The Recycle Bin is replaced.</summary>
public sealed class FileUnlockTests : IDisposable
{
    private readonly ResidueTestEnvironment _env = new("unlock");
    private readonly string _folder;
    private readonly List<string> _recycled = [];

    public FileUnlockTests() => _folder = Directory.CreateDirectory(Path.Combine(_env.Rules.UserProfile, "Documents", "work")).FullName;
    public void Dispose() => _env.Dispose();

    [Fact]
    public void A_file_in_use_names_its_process_and_is_free_after_it_closes()
    {
        var path = Create("report.txt");
        var service = Service();
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var held = service.Inspect(path, default);
            Assert.Equal((FileAccessState.InUse, FileBlock.None, true, false), (held.State, held.Block, held.ProcessesRead, held.CanChange));
            using var self = Process.GetCurrentProcess();
            Assert.Contains(held.Processes, process => process.Id == new ProcessIdentity(self.Id, self.StartTime.ToFileTimeUtc()));
            Assert.Equal(FileUnlockOutcome.InUse, service.Change(held, FileUnlockAction.Rename, "other.txt").Outcome);

            var folder = service.Inspect(_folder, default);
            Assert.Equal((FileAccessState.InUse, 1), (folder.State, folder.Held));
        }
        Assert.True(service.Inspect(path, default).CanChange);
        Assert.True(service.Inspect(_folder, default).CanChange);
    }

    [Fact]
    public void Nobody_found_and_no_answer_are_different_and_neither_frees_the_file()
    {
        var path = Create("report.txt");
        using var hold = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var empty = Service(_ => []).Inspect(path, default);
        var silent = Service(_ => null).Inspect(path, default);
        Assert.Equal((FileAccessState.InUse, true, 0), (empty.State, empty.ProcessesRead, empty.Processes.Count));
        Assert.Equal((FileAccessState.InUse, false, 0), (silent.State, silent.ProcessesRead, silent.Processes.Count));
    }

    [Fact]
    public void Refused_missing_and_unknown_are_told_apart()
    {
        Assert.Equal(FileAccessState.Missing, Service().Inspect(Path.Combine(_folder, "nothing.txt"), default).State);
        Assert.Equal((FileAccessState.InUse, FileAccessState.InUse, FileAccessState.AccessDenied, FileAccessState.Unknown),
            (FileUnlockService.StateOf(32), FileUnlockService.StateOf(33), FileUnlockService.StateOf(5), FileUnlockService.StateOf(303)));

        var path = Create("locked.txt");
        var user = WindowsIdentity.GetCurrent().User!;
        var (file, folder) = (new FileInfo(path), new DirectoryInfo(_folder));
        FileSystemAccessRule deny = new(user, FileSystemRights.Delete, AccessControlType.Deny), denyChild = new(user, FileSystemRights.DeleteSubdirectoriesAndFiles, AccessControlType.Deny);
        var (rules, parent) = (file.GetAccessControl(), folder.GetAccessControl());
        rules.AddAccessRule(deny);
        parent.AddAccessRule(denyChild);
        file.SetAccessControl(rules);
        folder.SetAccessControl(parent);
        try
        {
            // Read the descriptor Windows actually persisted (SetAccessControl may add SE_DACL_AUTO_INHERITED).
            var before = file.GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);
            var service = Service();
            var refused = service.Inspect(path, default);
            Assert.Equal((FileAccessState.AccessDenied, false), (refused.State, refused.CanChange));
            Assert.Equal(FileUnlockOutcome.AccessDenied, service.Change(refused, FileUnlockAction.Recycle).Outcome);
            // The permissions are left as they were.
            Assert.Equal(before, file.GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access));
        }
        finally
        {
            parent.RemoveAccessRule(denyChild);
            folder.SetAccessControl(parent);
            rules.RemoveAccessRule(deny);
            file.SetAccessControl(rules);
        }
    }

    [Theory]
    [InlineData(nameof(FileUnlockAction.Rename))]
    [InlineData(nameof(FileUnlockAction.Recycle))]
    [InlineData(nameof(FileUnlockAction.Delete))]
    public void What_changed_after_the_review_is_left_alone(string name)
    {
        var action = Enum.Parse<FileUnlockAction>(name);
        foreach (var change in new Action<string>[]
        {
            path => File.AppendAllText(path, "more"),
            path => { File.Delete(path); File.WriteAllText(path, "another file"); },
        })
        {
            var path = Create("report.txt");
            var service = Service(bin: action != FileUnlockAction.Delete, before: () => change(path));
            Assert.Equal(FileUnlockOutcome.Changed, service.Change(service.Inspect(path, default), action, "new.txt").Outcome);
            Assert.True(File.Exists(path));
        }
        var held = Create("report.txt");
        FileStream? hold = null;
        var late = Service(bin: action != FileUnlockAction.Delete, before: () => hold = File.Open(held, FileMode.Open, FileAccess.Read, FileShare.Read));
        Assert.Equal(FileUnlockOutcome.InUse, late.Change(late.Inspect(held, default), action, "new.txt").Outcome);
        hold!.Dispose();
        Assert.True(File.Exists(held));
        Assert.Empty(_recycled);
    }

    [Fact]
    public void Renaming_and_moving_never_replace_anything()
    {
        var service = Service();
        var path = Create("report.txt", "mine");
        Create("taken.txt", "theirs");
        FileInspection Look(string item) => service.Inspect(item, default);
        foreach (var name in new[] { "", "report.txt", "a/b.txt", "..", "NUL", "end.", "a:b" })
            Assert.Equal(FileUnlockOutcome.BadName, service.Change(Look(path), FileUnlockAction.Rename, name).Outcome);
        Assert.Equal(FileUnlockOutcome.Exists, service.Change(Look(path), FileUnlockAction.Rename, "taken.txt").Outcome);
        Assert.Equal("theirs", File.ReadAllText(Path.Combine(_folder, "taken.txt")));

        var renamed = service.Change(Look(path), FileUnlockAction.Rename, "Report.txt");
        Assert.Equal((FileUnlockOutcome.Done, Path.Combine(_folder, "Report.txt")), (renamed.Outcome, renamed.NewPath));
        var target = Directory.CreateDirectory(Path.Combine(_env.Rules.UserProfile, "Documents", "archive")).FullName;
        Assert.Equal(FileUnlockOutcome.SameFolder, service.Change(Look(renamed.NewPath!), FileUnlockAction.Move, _folder).Outcome);
        Assert.Equal(FileUnlockOutcome.BadFolder, service.Change(Look(renamed.NewPath!), FileUnlockAction.Move, Path.Combine(target, "missing")).Outcome);
        Assert.Equal(FileUnlockOutcome.Protected, service.Change(Look(renamed.NewPath!), FileUnlockAction.Move, _env.ProgramData).Outcome);
        Assert.Equal(FileUnlockOutcome.Done, service.Change(Look(renamed.NewPath!), FileUnlockAction.Move, target).Outcome);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(target, "Report.txt")));

        Assert.Equal(FileUnlockOutcome.BadFolder, service.Change(Look(_folder), FileUnlockAction.Move, Directory.CreateDirectory(Path.Combine(_folder, "inside")).FullName).Outcome);
        Assert.Equal(FileUnlockOutcome.Done, service.Change(Look(_folder), FileUnlockAction.Move, target).Outcome);
        Assert.Equal("theirs", File.ReadAllText(Path.Combine(target, "work", "taken.txt")));
    }

    [Fact]
    public void Deleting_uses_the_recycle_bin_and_is_permanent_only_without_one_and_only_for_a_file()
    {
        var path = Create("report.txt");
        var service = Service();
        Assert.Equal(FileUnlockOutcome.BinAvailable, service.Change(service.Inspect(path, default), FileUnlockAction.Delete).Outcome);
        Assert.Equal(FileUnlockOutcome.Done, service.Change(service.Inspect(path, default), FileUnlockAction.Recycle).Outcome);
        Assert.Equal([path], _recycled);
        Assert.Equal(FileUnlockOutcome.Done, service.Change(service.Inspect(_folder, default), FileUnlockAction.Recycle).Outcome);
        Assert.Equal([path, _folder], _recycled);

        Directory.CreateDirectory(_folder);
        Create("report.txt");
        var binless = Service(bin: false);
        Assert.Equal(FileUnlockOutcome.BinUnavailable, binless.Change(binless.Inspect(path, default), FileUnlockAction.Recycle).Outcome);
        Assert.Equal(FileUnlockOutcome.Protected, binless.Change(binless.Inspect(_folder, default), FileUnlockAction.Delete).Outcome);
        // A read-only file is not made writable to delete it.
        File.SetAttributes(path, FileAttributes.ReadOnly);
        Assert.Equal(FileUnlockOutcome.AccessDenied, binless.Change(binless.Inspect(path, default), FileUnlockAction.Delete).Outcome);
        File.SetAttributes(path, FileAttributes.Normal);
        Assert.Equal(FileUnlockOutcome.Done, binless.Change(binless.Inspect(path, default), FileUnlockAction.Delete).Outcome);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Critical_places_cannot_be_changed_even_when_they_can_be_looked_at()
    {
        var service = Service();
        var profile = _env.Rules.UserProfile;
        void Blocked(FileBlock expected, string path) => Assert.Equal(expected, service.Protection(path, out _));
        Blocked(FileBlock.Network, @"\\server\share\file.txt");
        Blocked(FileBlock.Invalid, "file.txt");
        Blocked(FileBlock.Invalid, @"C:\folder\file.txt:stream");
        Blocked(FileBlock.Windows, @"C:\");
        Blocked(FileBlock.Windows, @"C:\$Recycle.Bin\x");
        Blocked(FileBlock.Windows, Path.Combine(_env.WindowsDir, "System32", "x.dll"));
        Blocked(FileBlock.Windows, _env.Root);
        Blocked(FileBlock.Windows, Path.Combine(profile, "NTUSER.DAT"));
        Blocked(FileBlock.Programs, Path.Combine(_env.ProgramFiles, "App", "app.exe"));
        Blocked(FileBlock.Programs, Path.Combine(_env.ProgramData, "App"));
        Blocked(FileBlock.WinCore, Path.Combine(_env.AppBase, "WinCoreManager.exe"));
        Blocked(FileBlock.PersonalFolder, profile);
        Blocked(FileBlock.PersonalFolder, Path.Combine(profile, "Documents"));
        Blocked(FileBlock.PersonalFolder, _env.Roaming);
        Blocked(FileBlock.PersonalFolder, Path.Combine(_env.Local, "Temp"));
        Blocked(FileBlock.SharedData, Path.Combine(_env.Roaming, "Microsoft", "Windows", "Start Menu", "Programs", "Startup", "x.lnk"));
        Blocked(FileBlock.OtherUser, Path.Combine(_env.Root, "Users", "other", "x.txt"));
        Blocked(FileBlock.None, Path.Combine(_env.Local, "Temp", "x.tmp"));
        Blocked(FileBlock.None, Path.Combine(profile, "Documents", "x.txt"));

        var program = Path.Combine(_env.ProgramFiles, "app.txt");
        File.WriteAllText(program, "x");
        var seen = service.Inspect(program, default);
        Assert.Equal((FileAccessState.Free, FileBlock.Programs, false), (seen.State, seen.Block, seen.CanChange));
        // Not even a review that claims there is no protection is believed.
        Assert.Equal(FileUnlockOutcome.Protected, service.Change(seen with { Block = FileBlock.None }, FileUnlockAction.Recycle).Outcome);
        Assert.True(File.Exists(program));
    }

    [Fact]
    public void Links_junctions_and_shared_files_are_only_described()
    {
        var service = Service();
        var outside = Directory.CreateDirectory(Path.Combine(_env.Root, "outside")).FullName;
        File.WriteAllText(Path.Combine(outside, "canary.txt"), "alive");
        var junction = Path.Combine(_folder, "junction");
        using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{outside}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!) mklink.WaitForExit();
        Assert.Equal(FileBlock.Link, service.Inspect(junction, default).Block);
        Assert.Equal(FileBlock.Link, service.Inspect(Path.Combine(junction, "canary.txt"), default).Block);
        Assert.Equal(FileBlock.Link, service.Inspect(_folder, default).Block);
        Directory.Delete(junction);

        var path = Create("report.txt");
        Assert.True(CreateHardLinkW(Path.Combine(_folder, "twin.txt"), path, 0));
        Assert.Equal(FileBlock.HardLink, service.Inspect(path, default).Block);
        var system = Create("system.txt");
        File.SetAttributes(system, FileAttributes.System);
        Assert.Equal(FileBlock.SystemItem, service.Inspect(system, default).Block);

        // A junction put in the place of the folder after the review.
        var target = Directory.CreateDirectory(Path.Combine(_folder, "target")).FullName;
        File.WriteAllText(Path.Combine(target, "canary.txt"), "alive");
        var swapped = Service(before: () =>
        {
            Directory.Delete(target, recursive: true);
            using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{target}\" \"{outside}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
            mklink.WaitForExit();
        });
        Assert.Equal(FileUnlockOutcome.Failed, swapped.Change(swapped.Inspect(target, default), FileUnlockAction.Recycle).Outcome);
        Assert.Equal("alive", File.ReadAllText(Path.Combine(outside, "canary.txt")));
        Assert.Empty(_recycled);
    }

    [Fact]
    public async Task A_program_is_asked_to_close_only_while_it_is_the_one_that_was_shown()
    {
        var path = Create("report.txt");
        var script = $"$f = [IO.File]::Open('{path}', 'Open', 'Read', 'Read'); [Console]::Out.WriteLine('ready'); [Console]::In.ReadLine()";
        using var holder = Process.Start(new ProcessStartInfo("powershell.exe", ["-NoProfile", "-Command", script]) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardInput = true })!;
        try
        {
            Assert.Equal("ready", await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30)));
            var shown = Assert.Single(Service().Inspect(path, default).Processes);
            Assert.Equal(holder.Id, shown.Id.Pid);
            // Same PID with another creation time: a different process.
            Assert.Null(await LockingProcessCloser.CloseAsync(shown with { Id = shown.Id with { Created = shown.Id.Created - 1 } }, default));
            // Found by the identity that the Restart Manager gave, and left open because it is a program of Windows without a window.
            Assert.NotNull(await LockingProcessCloser.CloseAsync(shown, default));
            Assert.False(holder.HasExited);
        }
        finally
        {
            holder.StandardInput.Close();
            if (!holder.WaitForExit(10_000)) holder.Kill();
        }
    }

    /// <summary>A new native function in the tools needs a decision: no driver, injection, closing of handles of others, end of processes, permissions or deletion at restart.</summary>
    [Fact]
    public void The_tools_only_declare_the_native_functions_that_were_reviewed()
    {
        var native = typeof(FileUnlockService).Assembly.GetTypes().Where(type => type.Namespace == typeof(FileUnlockService).Namespace)
            .SelectMany(type => type.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttribute<DllImportAttribute>() is not null).Select(method => method.Name).Order(StringComparer.Ordinal);
        Assert.Equal(["AdjustTokenPrivileges", "ExitWindowsEx", "GetCurrentProcess", "GetPwrCapabilities", "LockWorkStation", "LookupPrivilegeValueW", "OpenProcessToken",
            "RmEndSession", "RmGetList", "RmRegisterResources", "RmStartSession", "SetSuspendState", "SetThreadExecutionState"], native);
    }

    private string Create(string name, string text = "text")
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    private FileUnlockService Service(Func<IReadOnlyList<string>, IReadOnlyList<LockingProcess>?>? locks = null, bool bin = true, Action? before = null)
    {
        var fakeBin = Directory.CreateDirectory(Path.Combine(_env.Root, "bin")).FullName;
        return new(_env.Rules, [Path.Combine(_env.Rules.UserProfile, "Documents")], bin: new(guard =>
        {
            Assert.True(guard.AllowDelete(guard.Path));
            var recycled = Path.Combine(fakeBin, Guid.NewGuid().ToString("N"));
            Directory.Move(guard.Path, recycled);
            guard.Deleted(0, recycled);
            _recycled.Add(guard.Path);
            return guard.Verdict(0, 0, aborted: false);
        }), locks: locks) { BinAvailable = _ => bin, BeforeChange = before };
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string link, string file, nint security);
}
