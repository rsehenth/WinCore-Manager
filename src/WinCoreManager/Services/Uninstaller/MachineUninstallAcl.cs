using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace WinCoreManager.Services.Uninstaller;

internal static class MachineUninstallAcl
{
    private const uint OwnerGroupAndDacl = 0x7;
    private const uint MaximumAllowed = 0x02000000;
    private const string Everyone = "S-1-1-0";
    private const string AnonymousLogon = "S-1-5-7";
    private const string OwnerRights = "S-1-3-4";
    private const string PrincipalSelf = "S-1-5-10";
    private static readonly HashSet<string> TrustedOwners =
    [
        "S-1-5-18", // Local System
        "S-1-5-32-544", // Administrators
        "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", // TrustedInstaller
    ];

    internal static RawSecurityDescriptor ReadFile(string path) =>
        ReadDescriptor(GetNamedSecurityInfo(path, 1, OwnerGroupAndDacl, 0, 0, 0, 0, out var descriptor), descriptor);

    internal static RawSecurityDescriptor ReadFile(SafeFileHandle file) =>
        ReadDescriptor(GetSecurityInfo(file, 1, OwnerGroupAndDacl, 0, 0, 0, 0, out var descriptor), descriptor);

    internal static RawSecurityDescriptor ReadRegistryKey(SafeRegistryHandle key) =>
        ReadDescriptor(GetSecurityInfo(key, 4, OwnerGroupAndDacl, 0, 0, 0, 0, out var descriptor), descriptor);

    private static RawSecurityDescriptor ReadDescriptor(uint status, nint descriptor)
    {
        if (status != 0) throw new Win32Exception((int)status);
        try
        {
            var bytes = new byte[GetSecurityDescriptorLength(descriptor)];
            Marshal.Copy(descriptor, bytes, 0, bytes.Length);
            return new(bytes, 0);
        }
        finally { _ = LocalFree(descriptor); }
    }

    internal static bool IsAdministratorControlled(RawSecurityDescriptor descriptor, uint writeMask,
        bool registry, bool allowLegacyTerminalAce, bool inheritedOnly)
    {
        // An untrusted owner can normally change the DACL. Require a trusted owner even when
        // OWNER RIGHTS happens to constrain the current descriptor.
        if (descriptor.Owner is not { } owner || !TrustedOwners.Contains(owner.Value) ||
            !descriptor.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclPresent) ||
            descriptor.DiscretionaryAcl is null)
            return false;

        // Authz expects object-specific masks. Work on a copy and preserve the order of
        // every ACE that could affect the write decision.
        var copy = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(copy, 0);
        var mapped = new RawSecurityDescriptor(copy, 0);
        var dacl = mapped.DiscretionaryAcl!;
        var mapping = registry
            ? new GenericMapping(0x20019, 0x20006, 0x20019, 0xF003F)
            : new GenericMapping(0x120089, 0x120116, 0x1200A0, 0x1F01FF);
        var candidates = new HashSet<SecurityIdentifier>();
        var legacyGrantPresent = false;
        for (var index = 0; index < dacl.Count; index++)
        {
            var entry = dacl[index];
            if ((entry.AceFlags & AceFlags.InheritOnly) != 0) continue;
            if (entry is not QualifiedAce ace ||
                ace.AceQualifier is not (AceQualifier.AccessAllowed or AceQualifier.AccessDenied))
                return false;

            var rawMask = unchecked((uint)ace.AccessMask);
            var mask = rawMask;
            MapGenericMask(ref mask, in mapping);
            ace.AccessMask = unchecked((int)mask);
            var affectsWrites = (mask & writeMask) != 0;
            var sid = ace.SecurityIdentifier;
            // No object-type list, self SID or conditional claims is available for these
            // checks. A read/execute-only ACE cannot affect the requested write bits.
            if (ace is not CommonAce { IsCallback: false } || sid.Value == PrincipalSelf)
            {
                if (affectsWrites) return false;
                dacl.RemoveAce(index--);
                continue;
            }
            if (ace.AceQualifier != AceQualifier.AccessAllowed || !affectsWrites ||
                TrustedOwners.Contains(sid.Value) || sid.Value == OwnerRights)
                continue;
            // Preserve the exact legacy client-template ACE. The actual standard token is still
            // checked against the unfiltered DACL whenever this grant is present.
            if (registry && allowLegacyTerminalAce && sid.Value == "S-1-5-13" && rawMask == 0x3001F &&
                (!inheritedOnly || (ace.AceFlags & AceFlags.Inherited) != 0))
            {
                legacyGrantPresent = true;
                continue;
            }
            candidates.Add(sid);
        }

        if (candidates.Count == 0 && !legacyGrantPresent) return true;
        var mappedBytes = new byte[mapped.BinaryLength];
        mapped.GetBinaryForm(mappedBytes, 0);

        if (!AuthzInitializeResourceManager(1 /* NO_AUDIT */, 0, 0, 0, 0, out var manager))
            throw new Win32Exception();
        using (manager)
        using (var token = OpenStandardToken())
        {
            if (!AuthzInitializeContextFromToken(0, token, manager, 0, 0, 0, out var current))
                throw new Win32Exception();
            using (current)
                if (!DeniesWrites(current, mappedBytes, writeMask)) return false;

            foreach (var sid in candidates)
            {
                // A local standard token is one principal. Also check each other write trustee
                // without assuming membership in unrelated deny groups. Everyone applies to
                // ordinary logons. Authenticated Users excludes Guest, so it is not assumed
                // for other trustees. Anonymous logon additionally gets its own context.
                using var trustee = CreateSidContext(manager, sid);
                if (sid.Value == AnonymousLogon && !DeniesWrites(trustee, mappedBytes, writeMask)) return false;
                if (sid.Value == Everyone)
                {
                    if (!DeniesWrites(trustee, mappedBytes, writeMask)) return false;
                    continue;
                }
                using var withEveryone = AddEveryone(trustee);
                if (!DeniesWrites(withEveryone, mappedBytes, writeMask)) return false;
            }
        }
        return true;
    }

    /// <summary>Whether the user's standard token could create entries in the folder itself. True when the account has
    /// no separate standard token (UAC disabled), because elevation then adds nothing.</summary>
    internal static bool StandardTokenCanAddTo(string directory)
    {
        SafeAccessTokenHandle token;
        try { token = OpenStandardToken(); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 5) { return true; }
        using (token)
        {
            var descriptor = ReadFile(directory);
            var bytes = new byte[descriptor.BinaryLength];
            descriptor.GetBinaryForm(bytes, 0);
            if (!AuthzInitializeResourceManager(1 /* NO_AUDIT */, 0, 0, 0, 0, out var manager)) throw new Win32Exception();
            using (manager)
            {
                if (!AuthzInitializeContextFromToken(0, token, manager, 0, 0, 0, out var context)) throw new Win32Exception();
                using (context) return !DeniesWrites(context, bytes, 0x6 /* FILE_ADD_FILE | FILE_ADD_SUBDIRECTORY */);
            }
        }
    }

    internal static SafeAccessTokenHandle OpenStandardToken()
    {
        const int TokenElevationType = 18, TokenLinkedToken = 19, TokenElevation = 20;
        const int FullToken = 2;
        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query | TokenAccessLevels.Duplicate);
        if (!GetTokenInformation(identity.AccessToken, TokenElevationType, out int type, sizeof(int), out _))
            throw new Win32Exception();
        using var linked = type == FullToken ? ReadLinkedToken(identity.AccessToken, TokenLinkedToken) : null;
        var token = linked ?? identity.AccessToken;
        if (!GetTokenInformation(token, TokenElevation, out int elevated, sizeof(int), out _))
            throw new Win32Exception();
        if (elevated != 0) throw new Win32Exception(5);
        if (!DuplicateToken(token, 1 /* SecurityIdentification */, out var copy))
            throw new Win32Exception();
        return copy;
    }

    private static SafeAccessTokenHandle ReadLinkedToken(SafeAccessTokenHandle token, int informationClass)
    {
        if (!GetTokenInformation(token, informationClass, out nint linked, nint.Size, out _))
            throw new Win32Exception();
        return new(linked);
    }

    private static AuthzContext CreateSidContext(AuthzManager manager, SecurityIdentifier sid)
    {
        var bytes = SidBytes(sid);
        if (!AuthzInitializeContextFromSid(2 /* SKIP_TOKEN_GROUPS */, bytes, manager, 0, 0, 0, out var context))
            throw new Win32Exception();
        return context;
    }

    private static AuthzContext AddEveryone(AuthzContext context)
    {
        var pin = GCHandle.Alloc(SidBytes(new SecurityIdentifier(Everyone)), GCHandleType.Pinned);
        try
        {
            var group = new SidAndAttributes(pin.AddrOfPinnedObject(), 4 /* SE_GROUP_ENABLED */);
            if (!AuthzAddSidsToContext(context, in group, 1, 0, 0, out var result))
                throw new Win32Exception();
            return result;
        }
        finally { pin.Free(); }
    }

    private static byte[] SidBytes(SecurityIdentifier sid)
    {
        var bytes = new byte[sid.BinaryLength];
        sid.GetBinaryForm(bytes, 0);
        return bytes;
    }

    private static bool DeniesWrites(AuthzContext context, byte[] descriptor, uint writeMask)
    {
        var request = new AccessRequest { DesiredAccess = MaximumAllowed };
        var result = new uint[2];
        var pin = GCHandle.Alloc(result, GCHandleType.Pinned);
        try
        {
            var buffer = pin.AddrOfPinnedObject();
            var reply = new AccessReply { Length = 1, Granted = buffer, Errors = buffer + sizeof(uint) };
            if (!AuthzAccessCheck(0, context, in request, 0, descriptor, 0, 0, ref reply, 0))
                throw new Win32Exception();
            const uint AccessDenied = 5;
            if (result[1] != 0 && result[1] != AccessDenied)
                throw new Win32Exception((int)result[1]);
            return (result[0] & writeMask) == 0;
        }
        finally { pin.Free(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct GenericMapping(uint Read, uint Write, uint Execute, uint All);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct SidAndAttributes(nint Sid, uint Attributes);

    [StructLayout(LayoutKind.Sequential)]
    private struct AccessRequest
    {
        internal uint DesiredAccess;
        private nint PrincipalSelfSid, ObjectTypeList;
        private uint ObjectTypeListLength;
        private nint OptionalArguments;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccessReply
    {
        internal uint Length;
        internal nint Granted;
        private nint SaclEvaluationResults;
        internal nint Errors;
    }

    private sealed class AuthzManager() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() => AuthzFreeResourceManager(handle);
    }

    private sealed class AuthzContext() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() => AuthzFreeContext(handle);
    }

    [DllImport("advapi32.dll", EntryPoint = "GetNamedSecurityInfoW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetNamedSecurityInfo(string name, int type, uint flags,
        nint owner, nint group, nint dacl, nint sacl, out nint descriptor);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetSecurityInfo(SafeFileHandle file, int type, uint flags,
        nint owner, nint group, nint dacl, nint sacl, out nint descriptor);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetSecurityInfo(SafeRegistryHandle key, int type, uint flags,
        nint owner, nint group, nint dacl, nint sacl, out nint descriptor);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetSecurityDescriptorLength(nint descriptor);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint LocalFree(nint memory);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void MapGenericMask(ref uint mask, in GenericMapping mapping);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int type, out int value, int size, out int returned);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int type, out nint value, int size, out int returned);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateToken(SafeAccessTokenHandle token, int level, out SafeAccessTokenHandle copy);

    [DllImport("authz.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AuthzInitializeResourceManager(uint flags, nint access, nint compute, nint free,
        nint name, out AuthzManager manager);

    [DllImport("authz.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AuthzInitializeContextFromToken(uint flags, SafeAccessTokenHandle token, AuthzManager manager,
        nint expiration, long identifier, nint arguments, out AuthzContext context);

    [DllImport("authz.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AuthzInitializeContextFromSid(uint flags, byte[] sid, AuthzManager manager,
        nint expiration, long identifier, nint arguments, out AuthzContext context);

    [DllImport("authz.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AuthzAddSidsToContext(AuthzContext existing, in SidAndAttributes groups, uint count,
        nint restricted, uint restrictedCount, out AuthzContext context);

    [DllImport("authz.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AuthzAccessCheck(uint flags, AuthzContext context, in AccessRequest request, nint audit,
        byte[] descriptor, nint optionalDescriptors, uint count, ref AccessReply reply, nint cachedResults);

    [DllImport("authz.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AuthzFreeResourceManager(nint manager);

    [DllImport("authz.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AuthzFreeContext(nint context);
}
