using System.Runtime.InteropServices;

namespace WinCoreManager.Services.Functional;

// WUA requires a callback object even when completion is observed through ISearchJob.IsCompleted.
[ComVisible(true), Guid("88aee058-d4b0-4725-a2f1-814a67ae964c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IWindowsUpdateSearchCallback
{
    void Invoke([MarshalAs(UnmanagedType.Interface)] object job, [MarshalAs(UnmanagedType.Interface)] object args);
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class DriverSearchCallback : IWindowsUpdateSearchCallback
{
    void IWindowsUpdateSearchCallback.Invoke(object job, object args) { }
}

[ComVisible(true), Guid("77254866-9f5b-4c8e-b9e2-c77a8530d64b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IWindowsUpdateDownloadCompleted
{
    void Invoke([MarshalAs(UnmanagedType.Interface)] object job, [MarshalAs(UnmanagedType.Interface)] object args);
}

[ComVisible(true), Guid("8c3f1cdd-6173-4591-aebd-a56a53ca77c1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IWindowsUpdateDownloadProgress
{
    void Invoke([MarshalAs(UnmanagedType.Interface)] object job, [MarshalAs(UnmanagedType.Interface)] object args);
}

[ComVisible(true), Guid("45f4f6f3-d602-4f98-9a8a-3efa152ad2d3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IWindowsUpdateInstallCompleted
{
    void Invoke([MarshalAs(UnmanagedType.Interface)] object job, [MarshalAs(UnmanagedType.Interface)] object args);
}

[ComVisible(true), Guid("e01402d5-f8da-43ba-a012-38894bd048f1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IWindowsUpdateInstallProgress
{
    void Invoke([MarshalAs(UnmanagedType.Interface)] object job, [MarshalAs(UnmanagedType.Interface)] object args);
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class DriverJobCallback : IWindowsUpdateDownloadCompleted, IWindowsUpdateDownloadProgress,
    IWindowsUpdateInstallCompleted, IWindowsUpdateInstallProgress
{
    // Completion is polled on the worker that owns the WUA job.
    public void Invoke(object job, object args) { }
}
