using System.ComponentModel;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using WinCore.SensorClient;
using WinCore.SensorContracts;
using static WinCore.SensorClient.SensorServiceControl;

namespace WinCore.SensorSetup;

internal sealed class WindowsSensorInstallation : ISensorInstallation, IDisposable
{
    private const long MaximumFileBytes = 128 * 1024 * 1024;
    private readonly FileStream _lock;
    private readonly string _source;
    private readonly IReadOnlyDictionary<string, string> _pins;

    internal WindowsSensorInstallation(string source, IReadOnlyDictionary<string, string> pins)
    {
        (_source, _pins) = (source, pins);
        EnsureProtectedDirectory(SensorServiceLayout.ProductRoot);
        EnsureProtectedDirectory(SensorServiceLayout.Root);
        var path = Path.Combine(SensorServiceLayout.Root, "setup.lock");
        CheckOptionalFile(path);
        _lock = CreateProtectedFile(path, FileMode.OpenOrCreate, administrativeOnly: true);
    }

    public InstallRecord? ReadRecord() => SensorServiceLayout.ReadRecord();

    public void WriteRecord(InstallRecord? record)
    {
        CheckOptionalFile(SensorServiceLayout.Record);
        if (record is null) File.Delete(SensorServiceLayout.Record);
        else WriteAtomic(SensorServiceLayout.Record, record.ToString());
    }

    public bool CanManage(InstallRecord? record)
    {
        try
        {
            using var service = Open(AllAccess);
            return service is null || record is not null && service.HasExpectedImage(allowDisabled: true);
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1072) { return record is not null; }
    }

    public bool IsCurrent(InstallRecord record)
    {
        if (!SensorServiceLayout.IsPayloadIntact(SensorServiceLayout.Active, _pins)) return false;
        using var service = Open(QueryConfig | QueryStatus | ReadControl);
        return service is not null && service.HasExpectedImage() &&
            service.HasExpectedClientAccess(record.User) && service.HasMinimumPrivileges();
    }

    public void Stage()
    {
        ClearPayload(SensorServiceLayout.Incoming);
        EnsureProtectedDirectory(SensorServiceLayout.Incoming);
        foreach (var (name, _) in SensorServiceLayout.Files)
        {
            var source = Path.Combine(_source, name);
            var destination = Path.Combine(SensorServiceLayout.Incoming, name);
            using var package = SensorPackageFile.Open(source);
            var input = package.Stream;
            if (input.Length is <= 0 or > MaximumFileBytes || !SensorServiceLayout.HashMatches(input, _pins[name]))
                throw new UnauthorizedAccessException("SensorHost package integrity verification failed.");
            input.Position = 0;
            using var output = CreateProtectedFile(destination, FileMode.CreateNew);
            input.CopyTo(output);
            output.Flush(flushToDisk: true);
        }
        if (!SensorServiceLayout.IsPayloadIntact(SensorServiceLayout.Incoming, _pins))
            throw new UnauthorizedAccessException("Staged SensorHost package integrity verification failed.");
    }

    public void Quiesce()
    {
        try
        {
            using var service = Open(AllAccess);
            if (service is null) return;
            RequireExpectedImage(service);
            service.SetStartMode(Disabled);
            service.StopAndWait();
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1072) { WaitForRemoval(); }
    }

    public void ReplacePayload()
    {
        ClearPayload(SensorServiceLayout.Active);
        Directory.Move(SensorServiceLayout.Incoming, SensorServiceLayout.Active);
    }

    public void Configure(SecurityIdentifier user)
    {
        using var service = Open(AllAccess, create: true)!;
        RequireExpectedImage(service);
        service.Configure(user);
        service.SetStartMode(DemandStart);
    }

    public void Remove()
    {
        try
        {
            using var service = Open(AllAccess);
            if (service is not null)
            {
                RequireExpectedImage(service);
                service.Delete();
            }
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1072) { }
        WaitForRemoval();
        ClearPayload(SensorServiceLayout.Active);
        ClearPayload(SensorServiceLayout.Incoming);
    }

    internal void Log(SetupOperation operation, SecurityIdentifier user, SensorSetupExit result, int detail)
    {
        var path = Path.Combine(SensorServiceLayout.Root, "last-result.txt");
        WriteAtomic(path, $"{DateTimeOffset.UtcNow:O}|{operation}|{user.Value}|{SensorProtocol.HostVersion}|{result}|0x{detail:X8}");
    }

    public void Dispose() => _lock.Dispose();

    private static void WaitForRemoval()
    {
        var deadline = System.Diagnostics.Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(15))
        {
            try
            {
                using var service = Open(QueryStatus);
                if (service is null) return;
            }
            catch (Win32Exception e) when (e.NativeErrorCode == 1072) { }
            Thread.Sleep(100);
        }
        throw new TimeoutException("SensorHost removal is pending.");
    }

    private static void RequireExpectedImage(SensorServiceControl service)
    {
        if (!service.HasExpectedImage(allowDisabled: true))
            throw new UnauthorizedAccessException("The reserved SensorHost service name is in use.");
    }

    private static void EnsureProtectedDirectory(string path)
    {
        if (SensorServiceLayout.TryGetAttributes(path) is null)
        {
            if (!SensorServiceLayout.IsProtectedDirectory(Path.GetDirectoryName(path)!))
                throw new UnauthorizedAccessException("A SensorHost parent directory is untrusted.");
            var security = new DirectorySecurity();
            security.SetSecurityDescriptorSddlForm("O:BAG:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)(A;OICI;0x1200a9;;;AU)");
            new DirectoryInfo(path).Create(security);
        }
        if (!SensorServiceLayout.IsProtectedDirectory(path))
            throw new UnauthorizedAccessException("SensorHost installation directory is untrusted.");
    }

    private static void ClearPayload(string path)
    {
        if (SensorServiceLayout.TryGetAttributes(path) is null) return;
        if (!SensorServiceLayout.IsProtectedDirectory(path))
            throw new UnauthorizedAccessException("SensorHost payload directory is untrusted.");
        var entries = Directory.EnumerateFileSystemEntries(path).ToArray();
        if (entries.Any(entry => !SensorServiceLayout.Files.Any(file => file.Name == Path.GetFileName(entry)) ||
            !SensorServiceLayout.IsProtectedFile(entry)))
            throw new UnauthorizedAccessException("Unexpected files in the SensorHost payload directory.");
        foreach (var entry in entries) File.Delete(entry);
        Directory.Delete(path);
    }

    private static void CheckOptionalFile(string path)
    {
        if (SensorServiceLayout.TryGetAttributes(path) is not null && !SensorServiceLayout.IsProtectedFile(path))
            throw new UnauthorizedAccessException("SensorHost setup file is untrusted.");
    }

    private static FileStream CreateProtectedFile(string path, FileMode mode, bool administrativeOnly = false)
    {
        var security = new FileSecurity();
        security.SetSecurityDescriptorSddlForm("O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)" +
            (administrativeOnly ? "" : "(A;;0x1200a9;;;BU)(A;;0x1200a9;;;AU)"));
        return new FileInfo(path).Create(mode, FileSystemRights.ReadData | FileSystemRights.WriteData |
            FileSystemRights.ReadAttributes | FileSystemRights.Synchronize, FileShare.None, 4096, FileOptions.None, security);
    }

    private static void WriteAtomic(string destination, string contents)
    {
        CheckOptionalFile(destination);
        var temporary = destination + ".tmp";
        CheckOptionalFile(temporary);
        File.Delete(temporary);
        using (var stream = CreateProtectedFile(temporary, FileMode.CreateNew))
        {
            stream.Write(Encoding.UTF8.GetBytes(contents));
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, destination, overwrite: true);
    }
}
