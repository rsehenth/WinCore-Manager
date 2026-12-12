using System.Diagnostics;
using static WinCoreManager.Services.Uninstaller.ResidueRegistryIdentity;

namespace WinCoreManager.Services.Uninstaller;

internal static class RegistryProtocolReferences
{
    internal const string Classes = @"SOFTWARE\Classes";
    private const string Explorer = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer";
    private const string UrlAssociations = @"SOFTWARE\Microsoft\Windows\Shell\Associations\UrlAssociations";
    private const string Profiles = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";

    private static readonly HashSet<string> Reserved = new(Comparer)
    {
        "about", "blob", "callto", "data", "file", "ftp", "http", "https", "javascript", "ldap", "ldaps",
        "mailto", "mhtml", "news", "nntp", "shell", "smb", "sms", "tel", "urn", "vbscript", "ws", "wss",
        "applications", "clsid", "progid", "interface", "appid", "typelib", "protocols", "virtualstore",
    };

    internal static bool IsPrivateScheme(string name) =>
        name is { Length: >= 4 and <= 64 } && char.IsAsciiLetter(name[0]) &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.') &&
        !name.StartsWith("ms-", StringComparison.OrdinalIgnoreCase) &&
        !name.StartsWith("windows", StringComparison.OrdinalIgnoreCase) && !Reserved.Contains(name);

    internal static string? Scheme(string path)
    {
        if (!path.StartsWith(Classes + "\\", StringComparison.OrdinalIgnoreCase)) return null;
        var scheme = path[(Classes.Length + 1)..];
        return IsPrivateScheme(scheme) ? scheme : null;
    }

    internal static string Physical(RegistryInvestigationScope scope, string scheme) =>
        scope.Machine ? $@"\REGISTRY\MACHINE\{Classes}\{scheme}" : $@"\REGISTRY\USER\{scope.Sid}_Classes\{scheme}";

    internal static bool IsExclusive(IRegistryInvestigationReader reader, RegistryInvestigationScope owner,
        string scheme, CancellationToken token, bool mustExist = true)
    {
        if (!IsPrivateScheme(scheme) || reader.CurrentSid is not { Length: > 0 } sid) return false;
        var views = reader.HasAlternateView
            ? new[] { RegistryInvestigationView.Registry64, RegistryInvestigationView.Registry32 }
            : [RegistryInvestigationView.Registry32];
        var started = Stopwatch.StartNew();
        var probes = 0;
        try
        {
            var seen = false;
            foreach (var view in views)
            foreach (var machine in new[] { false, true })
            {
                var scope = new RegistryInvestigationScope(machine, machine ? null : sid, view);
                var registration = Read(scope, $@"{Classes}\{scheme}");
                if (registration.PhysicalPath is { } physical)
                {
                    if (!mustExist || !Comparer.Equals(physical, Physical(owner, scheme))) return false;
                    seen = true;
                }
                foreach (var kind in new[] { "Handler", "Filter" })
                    if (Read(scope, $@"{Classes}\PROTOCOLS\{kind}\{scheme}").PhysicalPath is not null) return false;
                if (!CheckCapabilities(scope) || !CheckClasses(scope) || !CheckDefaults(scope)) return false;
            }

            if (owner.Machine)
            {
                // Stored profiles outside the current user are beyond the authority of a single-user review.
                var machine = new RegistryInvestigationScope(true, null, views[0]);
                var profiles = Read(machine, Profiles, children: true);
                if (profiles.PhysicalPath is null || (profiles.Children ?? []).Any(profile =>
                    !Comparer.Equals(profile, sid) && profile is not ("S-1-5-18" or "S-1-5-19" or "S-1-5-20")))
                    return false;
            }
            return seen == mustExist;
        }
        catch (CoverageUnavailable) { return false; }

        bool CheckCapabilities(RegistryInvestigationScope scope)
        {
            var registrations = Read(scope, @"SOFTWARE\RegisteredApplications", values: true);
            if (registrations.Values?.Count != registrations.TotalValues && registrations.PhysicalPath is not null)
                return false;
            foreach (var entry in registrations.Values ?? [])
            {
                if (entry.Text is not [var path] || !path.StartsWith(@"SOFTWARE\", StringComparison.OrdinalIgnoreCase) ||
                    path.Length > 512 || !path.Split('\\').All(SafeName)) return false;
                if (Matches(Read(scope, path + @"\URLAssociations", values: true)) ||
                    Matches(Read(scope, path + @"\FileAssociations", values: true))) return false;
            }
            return true;
        }

        bool CheckClasses(RegistryInvestigationScope scope)
        {
            foreach (var entry in Read(scope, Classes, children: true).Children ?? [])
            {
                if (!EnumeratedSegment(entry)) return false;
                if (Comparer.Equals(entry, scheme)) continue;
                var path = $@"{Classes}\{entry}";
                if (entry.StartsWith('.'))
                {
                    if (Matches(Read(scope, path, select: name => name.Length == 0)) ||
                        Matches(Read(scope, path + @"\OpenWithProgids", values: true))) return false;
                }
                else if (!Infrastructure(entry) && Matches(Read(scope, path + @"\CurVer", select: name => name.Length == 0)))
                    return false;
            }
            foreach (var clsid in Read(scope, Classes + @"\CLSID", children: true).Children ?? [])
            {
                if (!EnumeratedSegment(clsid)) return false;
                foreach (var field in new[] { "ProgID", "VersionIndependentProgID" })
                    if (Matches(Read(scope, $@"{Classes}\CLSID\{clsid}\{field}", select: name => name.Length == 0)))
                        return false;
            }
            return true;
        }

        bool CheckDefaults(RegistryInvestigationScope scope)
        {
            if (scope.Machine) return true;
            if (Read(scope, $@"{UrlAssociations}\{scheme}").PhysicalPath is not null) return false;
            foreach (var root in new[] { UrlAssociations, Explorer + @"\FileExts" })
            foreach (var entry in Read(scope, root, children: true).Children ?? [])
            {
                if (!EnumeratedSegment(entry)) return false;
                var path = $@"{root}\{entry}";
                if (Matches(Read(scope, path + @"\UserChoice", select: name => Comparer.Equals(name, "ProgId"))) ||
                    Matches(Read(scope, path + @"\OpenWithProgids", values: true))) return false;
            }
            return true;
        }

        bool Matches(RegistryInvestigationRead read) => (read.Values ?? []).Any(value =>
            Comparer.Equals(value.Name, scheme) || value.Text.Any(label => Comparer.Equals(label.Trim(), scheme)));

        RegistryInvestigationRead Read(RegistryInvestigationScope scope, string path, bool children = false,
            bool values = false, Func<string, bool>? select = null)
        {
            Check();
            if (++probes > 65_536) throw new CoverageUnavailable();
            var read = reader.Read(scope, path, children, values ? _ => true : select, Check);
            if (read.Issue is not (null or RegistryInvestigationIssue.Missing) ||
                values && read.PhysicalPath is not null && read.TotalValues != read.Values?.Count)
                throw new CoverageUnavailable();
            return read;
        }

        void Check()
        {
            token.ThrowIfCancellationRequested();
            if (started.Elapsed > TimeSpan.FromSeconds(6)) throw new CoverageUnavailable();
        }
    }

    // Enumerated names can include a literal slash, and Explorer uses "." for extensionless files.
    // These segments are used only to read within an already enumerated parent. The native reader checks the physical path.
    private static bool EnumeratedSegment(string name) =>
        name.Length is > 0 and <= 255 && !name.Contains('\\') && !name.Any(char.IsControl);

    private static bool Infrastructure(string name) => name.Contains('\\') || Reserved.Contains(name) ||
        name.Equals("Wow6432Node", StringComparison.OrdinalIgnoreCase) || name.Equals("WowAA32Node", StringComparison.OrdinalIgnoreCase);

    private sealed class CoverageUnavailable : Exception;
}
