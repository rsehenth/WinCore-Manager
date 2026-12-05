using System.ComponentModel;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace WinCoreManager.Services.SelfUpdate;

internal sealed class PortableUpdateSession(bool? elevated = null, Func<SafeAccessTokenHandle?>? openDesktopToken = null)
{
    internal bool IsElevated => elevated ?? WindowsSessionCapabilities.IsAdministrator;

    internal UpdateState? GetBlock()
    {
        try { using var token = Open(); return null; }
        catch (UpdateException error) { return error.State; }
    }

    internal SafeAccessTokenHandle? Open()
    {
        if (!IsElevated) return null;
        try { return openDesktopToken is null ? WindowsSessionCapabilities.OpenStandardDesktopToken() : openDesktopToken(); }
        catch (WindowsSessionCapabilities.DesktopUserMismatchException ex)
        { throw new UpdateException(UpdateState.DifferentDesktopUser, ex); }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { throw new UpdateException(UpdateState.DesktopSessionUnavailable, ex); }
    }

    internal async Task<T> RunAsync<T>(Func<Task<T>> action)
    {
        using var token = Open();
        return await (token is null ? action() : WindowsIdentity.RunImpersonatedAsync(token, action)).ConfigureAwait(false);
    }

    internal static T Run<T>(SafeAccessTokenHandle? token, Func<T> action) =>
        token is null ? action() : WindowsIdentity.RunImpersonated(token, action);
}
