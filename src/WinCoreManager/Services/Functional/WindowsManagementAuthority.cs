using System.Runtime.InteropServices;

namespace WinCoreManager.Services.Functional;

// Negative answers are required from all probes; failures never authorize a write.
// AadResult e MdmResult são HRESULT: S_FALSE (1) é sucesso — NetGetAadJoinInformation o devolve,
// com ponteiro nulo, quando o dispositivo não está no Entra. Só FAILED (< 0) é falha da sonda.
internal enum ManagementAuthority { Local, Organization, Unknown }
// AadJoinType segue DSREG_JOIN_TYPE: 1 = dispositivo ingressado no Entra, 2 = só conta corporativa
// registrada (workplace join), que não dá à organização autoridade de política sobre o dispositivo.
internal readonly record struct ManagementEvidence(int DomainResult, int DomainJoin, int AadResult, bool AadPresent, int MdmResult, bool MdmPresent,
    int AadJoinType = 1)
{
    internal ManagementAuthority Authority =>
        DomainResult != 0 || DomainJoin is < 1 or > 3 || AadResult < 0 || MdmResult < 0 ||
            AadPresent && AadJoinType is not (1 or 2) ? ManagementAuthority.Unknown :
        DomainJoin == 3 || AadPresent && AadJoinType == 1 || MdmPresent ? ManagementAuthority.Organization : ManagementAuthority.Local;
}

internal static class WindowsManagementAuthority
{
    internal static ManagementAuthority Read()
    {
        IntPtr domainName = IntPtr.Zero, aadInfo = IntPtr.Zero;
        try
        {
            var domainResult = NetGetJoinInformation(null, out domainName, out var join);
            var aadResult = NetGetAadJoinInformation(null, out aadInfo);
            var mdmResult = IsDeviceRegisteredWithManagement(out var registered, 0, IntPtr.Zero);
            var joinType = aadInfo == IntPtr.Zero ? 0 : Marshal.ReadInt32(aadInfo);
            return new ManagementEvidence(domainResult, join, aadResult, aadInfo != IntPtr.Zero, mdmResult, registered, joinType).Authority;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { return ManagementAuthority.Unknown; }
        finally
        {
            if (domainName != IntPtr.Zero) NetApiBufferFree(domainName);
            if (aadInfo != IntPtr.Zero) NetFreeAadJoinInformation(aadInfo);
        }
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] private static extern int NetGetJoinInformation(string? server, out IntPtr name, out int status);
    [DllImport("netapi32.dll")] private static extern int NetApiBufferFree(IntPtr buffer);
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] private static extern int NetGetAadJoinInformation(string? tenant, out IntPtr joinInfo);
    [DllImport("netapi32.dll")] private static extern void NetFreeAadJoinInformation(IntPtr joinInfo);
    [DllImport("MdmRegistration.dll", CharSet = CharSet.Unicode)] private static extern int IsDeviceRegisteredWithManagement([MarshalAs(UnmanagedType.Bool)] out bool registered, uint length, IntPtr upn);
}
