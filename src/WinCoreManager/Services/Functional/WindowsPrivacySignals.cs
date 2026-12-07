using System.Runtime.InteropServices;

namespace WinCoreManager.Services.Functional;

// Windows SDK WinRT ABI. The only clipboard calls are the two boolean settings queries.
internal static class WindowsPrivacySignals
{
    internal readonly record struct ClipboardSettings(bool? History, bool? Roaming, int? Error = null);

    internal static bool ReadAdvertisingEnabled() => WithFactory("Windows.System.UserProfile.AdvertisingManager",
        new("add3468c-a273-48cb-b346-3544522d5581"), factory =>
        {
            var get = Method<ReadPointer>(factory, 6);
            Marshal.ThrowExceptionForHR(get(factory, out var identifier));
            try { return WindowsGetStringLen(identifier) != 0; }
            finally { WindowsDeleteString(identifier); }
        });

    internal static Task<ClipboardSettings> ReadClipboardAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource<ClipboardSettings>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                var settings = WithFactory("Windows.ApplicationModel.DataTransfer.Clipboard",
                    new("d2ac1b6a-d29f-554b-b303-f0452345fe02"), factory =>
                    {
                        // IClipboardStatics2: only IsHistoryEnabled and IsRoamingEnabled.
                        var history = ReadClipboardFlag(factory, 10, out var historyError);
                        var roaming = ReadClipboardFlag(factory, 11, out var roamingError);
                        return new ClipboardSettings(history, roaming, historyError ?? roamingError);
                    });
                if (token.IsCancellationRequested) completion.TrySetCanceled(token);
                else completion.TrySetResult(settings);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { completion.TrySetCanceled(token); }
            catch (Exception ex) when (ex is COMException or InvalidCastException or EntryPointNotFoundException
                or PlatformNotSupportedException or UnauthorizedAccessException or DllNotFoundException)
            { completion.TrySetResult(new(null, null, ex.HResult)); }
            catch (Exception ex) { completion.TrySetException(ex); }
        }) { IsBackground = true, Name = "WinCore Clipboard Settings" };
        // The clipboard factory rejects MTA activation on some Windows builds.
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private static bool? ReadClipboardFlag(nint factory, int slot, out int? error)
    {
        var result = Method<ReadBoolean>(factory, slot)(factory, out var value);
        error = result < 0 ? result : null;
        return error is null ? value != 0 : null;
    }

    internal static bool ReadTailoredDiagnostics() => WithFactory("Windows.System.UserProfile.DiagnosticsSettings",
        new("72d2e80f-5390-4793-990b-3ccc7d6ac9c8"), factory =>
        {
            // IDiagnosticsSettingsStatics.GetDefault and IDiagnosticsSettings.get_CanUseDiagnosticsToTailorExperiences.
            var getDefault = Method<ReadPointer>(factory, 6);
            Marshal.ThrowExceptionForHR(getDefault(factory, out var settings));
            if (settings == 0) throw new InvalidOperationException("Diagnostics settings unavailable.");
            try
            {
                var get = Method<ReadBoolean>(settings, 6);
                Marshal.ThrowExceptionForHR(get(settings, out var enabled));
                return enabled != 0;
            }
            finally { Marshal.Release(settings); }
        });

    private static T Method<T>(nint instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));

    private static T WithFactory<T>(string runtimeClass, Guid iid, Func<nint, T> read)
    {
        var apartment = Thread.CurrentThread.GetApartmentState() == ApartmentState.STA ? 0u : 1u;
        Marshal.ThrowExceptionForHR(RoInitialize(apartment));
        try
        {
            Marshal.ThrowExceptionForHR(WindowsCreateString(runtimeClass, runtimeClass.Length, out var name));
            try
            {
                Marshal.ThrowExceptionForHR(RoGetActivationFactory(name, in iid, out var factory));
                try { return read(factory); }
                finally { Marshal.Release(factory); }
            }
            finally { WindowsDeleteString(name); }
        }
        finally { RoUninitialize(); }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int ReadPointer(nint instance, out nint value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int ReadBoolean(nint instance, out byte value);
    [DllImport("combase.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RoInitialize(uint type);
    [DllImport("combase.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void RoUninitialize();
    [DllImport("combase.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int WindowsCreateString(string value, int length, out nint handle);
    [DllImport("combase.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int WindowsDeleteString(nint handle);
    [DllImport("combase.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint WindowsGetStringLen(nint handle);
    [DllImport("combase.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RoGetActivationFactory(nint name, in Guid iid, out nint factory);
}
