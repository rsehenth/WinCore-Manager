using static WinCoreManager.Services.Uninstaller.ResidueRegistryIdentity;

namespace WinCoreManager.Services.Uninstaller;

internal sealed partial class ResidueRegistryInvestigator
{
    private sealed partial class Session
    {
        private ResidueIdentityObservation? CapturedConfiguration(RegistryInvestigationScope scope, string path, long stamp) =>
            identity.History.FirstOrDefault(item =>
                item is { Source: ResidueIdentitySource.Configuration, Kind: ResidueIdentityKind.RegistryKey,
                    RegistryConfigurationFingerprint: not null } &&
                item.RegistryLastWrite == stamp &&
                (scope.View == RegistryInvestigationView.Shared || item.Is64BitView == (scope.View == RegistryInvestigationView.Registry64)) &&
                Comparer.Equals(RegistryPath(item.Location), $@"{scope.Hive}\{path}"));

        private void ProveConfigurationTree(Budget budget, string path, RegistryInvestigationRead root, bool requireOwnerFields)
        {
            if (root is not { Issue: null, PhysicalPath: { } physical }) return;
            var members = ReadTree(budget, path, physical, (relative, read, digest) =>
                CapturedConfiguration(budget.Scope, RegistryResidueTree.Address(path, relative), read.Stamp)
                    ?.RegistryConfigurationFingerprint == digest &&
                read.Values!.All(CompatibleConfigurationValue) &&
                (!requireOwnerFields || relative.Length != 0 || ConfirmsConfigurationOwner(read)));
            if (members is null || members.Length < 2 || members[0].LastWrite != root.Stamp ||
                !Add(budget, path, root, null, RegistryAssociationBasis.PublisherProduct)) return;
            var key = (physical, (string?)null);
            _findings[key] = _findings[key] with
            {
                NarrowReference = true,
                DedicatedConfiguration = true,
                ContentFingerprint = ResidueOwnershipPolicy.Stamp(members),
                TreeProof = members,
            };
        }

        private HashSet<string>? _protocolNames;

        private bool HasProtocolNamespace(string scheme)
        {
            _protocolNames ??= identity.Names.Concat(identity.Images.Select(System.IO.Path.GetFileNameWithoutExtension).OfType<string>())
                .Select(alias => new string(alias.Where(char.IsAsciiLetterOrDigit).ToArray()))
                .Where(alias => alias.Length >= 4).ToHashSet(Comparer);
            if (_protocolNames.Contains(scheme)) return true;
            return _protocolNames.Any(label => scheme.StartsWith(label + "-", StringComparison.OrdinalIgnoreCase) ||
                scheme.StartsWith(label + ".", StringComparison.OrdinalIgnoreCase));
        }

        private int _protocolProofs;

        private void ProveProtocol(Budget budget, string scheme, string path, RegistryInvestigationRead marker)
        {
            if (identity.SnapshotId is null || marker.Issue is not null || marker.PhysicalPath is not { } physical ||
                !RegistryProtocolReferences.IsPrivateScheme(scheme) ||
                !Comparer.Equals(physical, RegistryProtocolReferences.Physical(budget.Scope, scheme)) ||
                !HasProtocolNamespace(scheme) || ++_protocolProofs > 4) return;

            string? image = null;
            string? icon = null;
            var members = ReadTree(budget, path, physical, (relative, read, digest) =>
            {
                var values = read.Values!;
                if (relative.Length == 0)
                    return values.Any(value => Comparer.Equals(value.Name, "URL Protocol") && value is { Type: 1, Text: [""] }) &&
                        values.All(value => Comparer.Equals(value.Name, "URL Protocol") ||
                            value is { Name.Length: 0, Type: 1, Text: [var label] } &&
                            label.StartsWith("URL:", StringComparison.OrdinalIgnoreCase));
                if (Comparer.Equals(relative, "DefaultIcon"))
                    return values is [{ Name.Length: 0, Type: 1, Text: [var iconRegistration] }] &&
                        RegisteredProgramIcon.TryParse(iconRegistration, out icon, out _);
                if (Comparer.Equals(relative, "shell"))
                    return values.Count == 0 || values is [{ Name.Length: 0, Type: 1, Text: ["open"] }];
                if (Comparer.Equals(relative, @"shell\open")) return values.Count == 0;
                if (!Comparer.Equals(relative, @"shell\open\command") ||
                    values is not [{ Name.Length: 0, Text: [var raw] } value] ||
                    !(raw.EndsWith(" \"%1\"", StringComparison.Ordinal) || raw.EndsWith(" %1", StringComparison.Ordinal) ||
                      raw.EndsWith(" \"%L\"", StringComparison.Ordinal)) ||
                    !NarrowProof(value, out image, out _) || image is null ||
                    identity.Match(image, false, false) != RegistryAssociationBasis.Executable) return false;
                return true;
            });

            if (members is not { Length: 4 or 5 } || image is null || (icon is not null && !Comparer.Equals(icon, image)) ||
                members[0].LastWrite != marker.Stamp ||
                !RegistryProtocolReferences.IsExclusive(owner._reader, budget.Scope, scheme, token) ||
                !Add(budget, path, marker, null, RegistryAssociationBasis.Executable)) return;

            var key = (physical, (string?)null);
            var previous = _findings[key];
            _findings[key] = previous with
            {
                Reasons = previous.Reasons.Where(reason => reason != RegistryAssociationBasis.Shared).ToArray(),
                NarrowReference = true,
                ContentFingerprint = ResidueOwnershipPolicy.Stamp(members),
                TreeProof = members,
                ReferencePath = image,
                ExclusiveProtocol = true,
            };
        }

        private RegistryResidueTreeMember[]? ReadTree(Budget budget, string path, string physical,
            Func<string, RegistryInvestigationRead, string, bool> proveNode)
        {
            var members = new List<RegistryResidueTreeMember>();
            var bytes = 0;
            return Visit("", 0) ? members.ToArray() : null;

            bool Visit(string relative, int depth)
            {
                if (depth > RegistryResidueTree.MaxDepth || members.Count >= RegistryResidueTree.MaxNodes)
                {
                    budget.Issues.Add(RegistryInvestigationIssue.Limited);
                    return false;
                }
                var read = budget.ReadConfigurationLeaf(RegistryResidueTree.Address(path, relative), treeNode: true);
                if (read.Issue is not null || read.Stamp <= 0 || read.SecurityDigest is not { } security ||
                    !Comparer.Equals(read.PhysicalPath, RegistryResidueTree.Address(physical, relative)) ||
                    read.Children is not { Count: <= RegistryResidueTree.MaxChildren } children ||
                    read.Values is not { Count: <= RegistryResidueTree.MaxValues } values || values.Count != read.TotalValues ||
                    children.Any(child => !RegistryResidueTree.SafeSegment(child) || identity.IsOtherName(child)) ||
                    values.Any(value => value.Fingerprint is null)) return false;
                bytes += read.NativeBytes;
                if (bytes > RegistryResidueTree.MaxBytes)
                {
                    budget.Issues.Add(RegistryInvestigationIssue.Limited);
                    return false;
                }

                var fingerprint = ResidueOwnershipPolicy.Stamp(values.OrderBy(value => value.Name, Comparer));
                if (!proveNode(relative, read, fingerprint)) return false;
                members.Add(new(relative, read.Stamp, fingerprint, security));
                foreach (var child in children.Order(Comparer))
                    if (!Visit(relative.Length == 0 ? child : RegistryResidueTree.Address(relative, child), depth + 1)) return false;
                return true;
            }
        }
    }
}
