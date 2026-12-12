using System.IO;
using WinCoreManager.Models;
using static WinCoreManager.Services.Uninstaller.ResidueRegistryIdentity;

namespace WinCoreManager.Services.Uninstaller;

internal sealed partial class ResidueRegistryInvestigator
{
    private sealed partial class Session
    {
        private static readonly HashSet<string> ReferenceValues = new(Comparer)
        {
            "", "AppPath", "ApplicationPath", "DisplayIcon", "Executable", "ExePath", "ImagePath", "InstallDir",
            "InstallLocation", "InstallPath", "InstallDirectory", "Path", "ProductCode", "ProductId", "QuietUninstallString",
            "UninstallString", "Module", "Library", "DllPath", "ServerPath", "ApplicationIcon", "ApplicationName",
        };

        private void ScanSoftware(Budget budget) => ScanConfiguration(budget, Software);

        private void ScanConfiguration(Budget budget, string root)
        {
            var publishers = identity.Publishers.Where(SafeChild).Where(name => !Comparer.Equals(name, "Microsoft")).ToArray();
            var names = identity.Names.Where(SafeChild)
                .Where(name => !new[] { "Classes", "Microsoft", "Policies", "Clients", "WOW6432Node" }.Contains(name, Comparer))
                .ToArray();
            foreach (var name in names)
                if (!publishers.Contains(name, Comparer))
                    Visit($@"{root}\{name}", 0, identity.Name(name), root == Software && Comparer.Equals(name, identity.Product),
                        requireOwnerFields: true);

            foreach (var publisher in publishers)
            {
                var path = $@"{root}\{publisher}";
                var read = budget.Read(path, children: true, select: ReferenceValues.Contains);
                ReadReferences(budget, path, read, shared: true, allowNarrow: true);
                foreach (var child in (read.Children ?? []).Where(SafeChild))
                {
                    if (identity.IsOtherName(child)) continue;
                    var dedicated = IsDedicatedRoot(publisher, child);
                    Visit($@"{path}\{child}", 0, names.Contains(child, Comparer) ? RegistryAssociationBasis.PublisherProduct : null,
                        dedicated);
                }
            }

            bool IsDedicatedRoot(string publisher, string product) => root == Software &&
                identity.SnapshotId is not null && target.IdentitySnapshot is { Publisher: { Length: > 0 } capturedPublisher } &&
                Comparer.Equals(publisher, capturedPublisher.Trim()) && Comparer.Equals(product, identity.Product) &&
                !Comparer.Equals(product, publisher);

            void Visit(string path, int depth, RegistryAssociationBasis? basis, bool dedicated = false,
                bool requireOwnerFields = false)
            {
                var read = budget.Read(path, children: true, select: ReferenceValues.Contains);
                ReadReferences(budget, path, read, shared: false, allowNarrow: true);
                if (basis is { } name) Add(budget, path, read, null, name);
                if (basis is null && depth == 0) return;
                if (depth == 0 && dedicated && read.Children is { Count: > 0 })
                    ProveConfigurationTree(budget, path, read, requireOwnerFields);
                if (!dedicated || !ProveConfigurationLeaf(budget, path, read, requireOwnerFields))
                    ProveLeaf(budget, path, read);
                foreach (var child in (read.Children ?? []).Where(SafeChild))
                {
                    if (depth == (dedicated ? RegistryResidueTree.MaxDepth : 2))
                    {
                        budget.Issues.Add(RegistryInvestigationIssue.Limited);
                        break;
                    }
                    if (!identity.IsOtherName(child))
                        Visit($@"{path}\{child}", depth + 1, null, dedicated && !requireOwnerFields);
                }
            }
        }

        private bool ProveConfigurationLeaf(Budget budget, string path, RegistryInvestigationRead observed,
            bool requireOwnerFields)
        {
            if (observed.Issue is not null || observed.Stamp <= 0 || observed.Children is not { Count: 0 } ||
                observed.PhysicalPath is null) return false;

            var pruneAfterValue = observed.TotalValues == 0
                ? target.RegistryPruning.Match(observed.PhysicalPath, observed.Stamp) : null;
            var captured = CapturedConfiguration(budget.Scope, path, observed.Stamp);
            if (captured is null && pruneAfterValue is null) return false;

            var read = budget.ReadConfigurationLeaf(path);
            if (read.Issue is not null || !Comparer.Equals(read.PhysicalPath, observed.PhysicalPath) ||
                read.Stamp != observed.Stamp || read.Children is not { Count: 0 } ||
                read.Values is not { Count: <= 64 } values || values.Count != read.TotalValues ||
                values.Any(value => !CompatibleConfigurationValue(value)) ||
                requireOwnerFields && pruneAfterValue is null && !ConfirmsConfigurationOwner(read)) return false;

            var fingerprint = ResidueOwnershipPolicy.Stamp(values.OrderBy(value => value.Name, Comparer));
            if ((pruneAfterValue is not null ? values.Count != 0 : fingerprint != captured?.RegistryConfigurationFingerprint) ||
                !Add(budget, path, read, null, RegistryAssociationBasis.PublisherProduct)) return false;
            var key = (read.PhysicalPath!, (string?)null);
            _findings[key] = _findings[key] with
            {
                NarrowReference = true,
                DedicatedConfiguration = true,
                ContentFingerprint = fingerprint,
                PruneAfterValue = pruneAfterValue,
            };
            if (values is [var single] && _findings.TryGetValue((read.PhysicalPath!, single.Name), out var value) &&
                value.NarrowReference && !value.IsProtected && value.ContentFingerprint == single.Fingerprint)
                _findings[(read.PhysicalPath!, single.Name)] = value with { CanProveEmptyAfterRemoval = true };
            return true;
        }

        private bool ConfirmsConfigurationOwner(RegistryInvestigationRead read)
        {
            if (Field(read, "ProductCode") is { } code &&
                identity.Match(code, false, false) == RegistryAssociationBasis.ProductCode) return true;

            return (Field(read, "Publisher") ?? Field(read, "CompanyName")) is { Length: > 0 } publisher &&
                Comparer.Equals(publisher.Trim(), target.IdentitySnapshot?.Publisher?.Trim()) &&
                (Field(read, "ProductName") ?? Field(read, "DisplayName") ?? Field(read, "ApplicationName")) is { } product &&
                Comparer.Equals(ResidueNameMatcher.TrimProductName(product), identity.Product);
        }

        private bool CompatibleConfigurationValue(RegistryInvestigationValue value)
        {
            if (value.Fingerprint is null || value.Name.Length > 256 || value.Name.Any(char.IsControl) ||
                !SafeConfigurationName(value.Name)) return false;

            foreach (var text in value.Text)
            {
                if (Comparer.Equals(value.Name, "ProductCode") &&
                    identity.Match(text, false, false) != RegistryAssociationBasis.ProductCode) return false;
                if (new[] { "ProductName", "DisplayName", "ApplicationName" }.Contains(value.Name, Comparer) &&
                    !Comparer.Equals(ResidueNameMatcher.TrimProductName(text), identity.Product)) return false;
                if (new[] { "Publisher", "CompanyName" }.Contains(value.Name, Comparer) &&
                    !Comparer.Equals(text.Trim(), target.IdentitySnapshot?.Publisher?.Trim())) return false;
                var basis = identity.Match(text, value.Type == 2, command: true);
                if (basis == RegistryAssociationBasis.OtherProduct || identity.IsOtherName(text)) return false;
                if (CommandPath(text, value.Type == 2) is not null &&
                    basis is not (RegistryAssociationBasis.Directory or RegistryAssociationBasis.Executable or
                        RegistryAssociationBasis.Library)) return false;
            }
            return true;
        }

        private void ScanArp(Budget budget)
        {
            var scope = budget.Scope;
            var registered = identity.Arp is { } arp && ResiduePathRules.IsUninstallEntryPath(arp) ? arp : null;
            var root = $@"{scope.Hive}\{Uninstall}\";
            var exactNames = new HashSet<string>(identity.ProductIds.Where(SafeChild), Comparer);
            if (registered is not null)
            {
                var logical = registered.Replace(@"\SOFTWARE\Wow6432Node\", @"\SOFTWARE\", StringComparison.OrdinalIgnoreCase);
                if (logical.StartsWith(root, StringComparison.OrdinalIgnoreCase)) exactNames.Add(Leaf(logical));
            }

            // A copied ARP name can belong to a reinstall or another product. It stays protected.
            foreach (var child in (budget.Read(Uninstall, children: true).Children ?? []).Where(SafeChild)
                .OrderByDescending(exactNames.Contains))
            {
                var path = $@"{Uninstall}\{child}";
                var read = budget.Read(path, select: name => ReferenceValues.Contains(name) ||
                    Comparer.Equals(name, "DisplayName") || Comparer.Equals(name, "Publisher"));
                var logical = $@"{scope.Hive}\{path}";
                var ownerName = Field(read, "DisplayName");
                var ownerConflict = ownerName is not null && !Comparer.Equals(
                    ResidueNameMatcher.TrimProductName(ownerName), identity.Product) &&
                    identity.Name(ResidueNameMatcher.TrimProductName(ownerName)) is null;
                if (ownerConflict) continue;
                var found = ReadReferences(budget, path, read, shared: false, restricted: true);
                var arpMatched = false;
                if (identity.ProductIds.Contains(child) &&
                    (scope.Machine ? identity.MsiContext is 0 or WindowsMsiInventory.Machine : identity.MsiContext != WindowsMsiInventory.Machine))
                    arpMatched = Add(budget, path, read, null, RegistryAssociationBasis.ProductCode, RegistryAssociationBasis.Restricted);
                else if (registered is not null && scope.Machine == identity.Machine &&
                    (Comparer.Equals(registered, logical) && !scope.Machine ||
                     Comparer.Equals(registered.Replace(@"\SOFTWARE\Wow6432Node\", @"\SOFTWARE\", StringComparison.OrdinalIgnoreCase), logical) &&
                     scope.View == (target.Program.Is64Bit && !registered.Contains(@"\Wow6432Node\", StringComparison.OrdinalIgnoreCase)
                         ? RegistryInvestigationView.Registry64 : RegistryInvestigationView.Registry32)))
                    arpMatched = Add(budget, path, read, null, RegistryAssociationBasis.Registration, RegistryAssociationBasis.Restricted);
                else if (found && ownerName is not null && identity.Publishers.Contains(Field(read, "Publisher"), Comparer))
                    arpMatched = Add(budget, path, read, null, RegistryAssociationBasis.PublisherProduct, RegistryAssociationBasis.Restricted);

                if (arpMatched && owner._orphanArpVerifier is not null)
                {
                    var fullRead = budget.Read(path, children: true, select: _ => true);
                    if (fullRead.Issue is null && fullRead.PhysicalPath is not null)
                        _arpCandidates.Add((scope, path, fullRead));
                }
            }
        }

        private void ScanAppPaths(Budget budget)
        {
            var root = CurrentVersion + @"\App Paths";
            var images = new HashSet<string>(identity.Images, Comparer);
            foreach (var child in (budget.Read(root, children: true).Children ?? []).Where(SafeChild).OrderByDescending(images.Contains))
            {
                var path = $@"{root}\{child}";
                var read = budget.Read(path, children: true, select: ReferenceValues.Contains);
                ReadReferences(budget, path, read, shared: false, allowNarrow: images.Contains(child));
                if (images.Contains(child)) ProveLeaf(budget, path, read);
                if (images.Contains(child) && Field(read, "") is { } image &&
                    identity.Match(image, Expand(read, ""), command: true) == RegistryAssociationBasis.Executable)
                    Add(budget, path, read, null, RegistryAssociationBasis.Executable);
            }
        }

        private void ScanStartup(Budget budget)
        {
            foreach (var source in new[] { "Run", "RunOnce" })
            {
                var path = $@"{CurrentVersion}\{source}";
                var read = budget.Read(path, select: _ => true);
                ReadReferences(budget, path, read, shared: true);
                if (source != "Run") continue;
                foreach (var value in read.Values ?? [])
                    if (value.Text is [var command] && identity.Match(command, value.Type == 2, command: true) == RegistryAssociationBasis.Executable)
                        _startup.Add((budget.Scope, value.Name));
            }
        }

        private void ScanStartupApproved(Budget budget)
        {
            var root = CurrentVersion + @"\Explorer\StartupApproved";
            foreach (var name in new[] { "Run", "Run32", "StartupFolder" })
            {
                var path = $@"{root}\{name}";
                var scope = budget.Scope;
                var linked = _startup.Where(item => item.Scope.Machine == scope.Machine &&
                    (name == "Run32" ? item.Scope.View == RegistryInvestigationView.Registry32 : item.Scope.View == scope.View))
                    .Select(item => item.Name).ToHashSet(Comparer);
                if (name == "StartupFolder")
                {
                    linked.Clear();
                    foreach (var shortcut in identity.History.Where(item => item.Kind == ResidueIdentityKind.Shortcut &&
                        item.Location.Contains(@"\Start Menu\Programs\Startup\", StringComparison.OrdinalIgnoreCase) &&
                        item.Target is { } destination && identity.Match(destination, false, false) == RegistryAssociationBasis.Executable))
                        if (shortcut.Location.StartsWith(@"C:\ProgramData\", StringComparison.OrdinalIgnoreCase) == scope.Machine)
                            linked.Add(Path.GetFileName(shortcut.Location));
                }
                var read = budget.Read(path, select: linked.Contains);
                foreach (var value in read.Values ?? [])
                    Add(budget, path, read, value, RegistryAssociationBasis.CrossReference, RegistryAssociationBasis.Shared);
            }
        }

        private void ScanRegisteredApplications(Budget budget)
        {
            const string root = @"SOFTWARE\RegisteredApplications";
            var read = budget.Read(root, select: _ => true);
            foreach (var value in read.Values ?? [])
            {
                if (value.Text is not [var link] || !link.StartsWith(Software + "\\", StringComparison.OrdinalIgnoreCase) ||
                    !link.EndsWith(@"\Capabilities", StringComparison.OrdinalIgnoreCase)) continue;
                var parts = link.Split('\\');
                if (parts.Length is < 3 or > 6 || !parts.All(SafeChild) ||
                    identity.Name(parts[^2]) is null && identity.Name(value.Name) is null) continue;
                var capability = budget.Read(link, select: ReferenceValues.Contains);
                if (Field(capability, "ApplicationName") is not { } name || identity.Name(name) is null) continue;
                var matched = ReadReferences(budget, link, capability, shared: false);
                if (!matched && !parts.Any(part => identity.Publishers.Contains(part, Comparer))) continue;
                Add(budget, root, read, value, RegistryAssociationBasis.CrossReference, RegistryAssociationBasis.Shared);
                Add(budget, link, capability, null, matched ? RegistryAssociationBasis.CrossReference : RegistryAssociationBasis.PublisherProduct);
            }
        }

        private void ScanCom(Budget budget)
        {
            var root = Classes + @"\CLSID";
            foreach (var child in (budget.Read(root, children: true).Children ?? []).Where(value => Guid.TryParseExact(value, "B", out _)))
            {
                var path = $@"{root}\{child}";
                var owned = false;
                var other = false;
                foreach (var kind in new[] { "InprocServer32", "LocalServer32" })
                {
                    var server = $@"{path}\{kind}";
                    var read = budget.Read(server, select: name => name.Length == 0 || Comparer.Equals(name, "ServerExecutable"));
                    foreach (var value in read.Values ?? [])
                    {
                        var basis = value.Text.Select(text => identity.Match(text, value.Type == 2, command: true, externalOnly: true))
                            .ToArray();
                        other |= basis.Contains(RegistryAssociationBasis.OtherProduct) ||
                            basis.Contains(null) && value.Text.Any(text => CommandPath(text, value.Type == 2) is not null);
                    }
                    owned |= ReadReferences(budget, server, read, shared: false);
                }
                var comId = (budget.Scope.Machine, budget.Scope.View, Guid.Parse(child));
                if (other) _otherCom.Add(comId);
                if (!owned) continue;
                if (!other) _ownedCom.Add(comId);
                var clsid = budget.Read(path, select: name => Comparer.Equals(name, "AppID"));
                Add(budget, path, clsid, null, RegistryAssociationBasis.CrossReference, RegistryAssociationBasis.Shared);
                if (other) continue;
                Link("AppID", Field(clsid, "AppID"));
                foreach (var kind in new[] { "ProgID", "VersionIndependentProgID", "TypeLib" })
                    Link(kind == "VersionIndependentProgID" ? "ProgID" : kind,
                        Field(budget.Read($@"{path}\{kind}", select: name => name.Length == 0), ""));

                void Link(string kind, string? id)
                {
                    if (SafeChild(id ?? "") && (kind == "ProgID" || Guid.TryParseExact(id, "B", out _)))
                        _comLinks.Add((budget.Scope, kind, id!));
                }
            }
        }

        private void ScanClassLinks(Budget budget)
        {
            foreach (var (kind, id) in _comLinks.Where(item => item.Scope.Machine == budget.Scope.Machine)
                .Select(item => (item.Kind, item.Id)).Distinct())
            {
                var path = kind == "ProgID" ? $@"{Classes}\{id}" : $@"{Classes}\{kind}\{id}";
                var read = budget.Read(path, children: kind == "TypeLib", select: ReferenceValues.Contains);
                if (kind == "ProgID")
                {
                    if (!OwnedClsid(budget.Scope, Field(budget.Read(path + @"\CLSID", select: name => name.Length == 0), ""))) continue;
                    _linkedClasses.Add((budget.Scope.Machine, id.ToUpperInvariant()));
                }
                Add(budget, path, read, null, RegistryAssociationBasis.CrossReference, RegistryAssociationBasis.Shared);
                if (kind != "TypeLib") continue;
                foreach (var version in (read.Children ?? []).Where(SafeChild))
                {
                    var versionPath = $@"{path}\{version}";
                    foreach (var language in (budget.Read(versionPath, children: true).Children ?? []).Where(SafeChild))
                        foreach (var platform in new[] { "win32", "win64" })
                        {
                            var platformPath = $@"{versionPath}\{language}\{platform}";
                            var leaf = budget.Read(platformPath, select: name => name.Length == 0);
                            ReadReferences(budget, platformPath, leaf, shared: true);
                        }
                }
            }
        }

        private readonly HashSet<(bool Machine, string ProgId)> _linkedClasses = new();
        private static readonly HashSet<string> InfrastructureClasses = new(Comparer)
        {
            "AppID", "CLSID", "TypeLib", "Interface", "Applications", "VirtualStore", "DirectShow", "Media Type",
            "MediaFoundation", "PackagedCom", "Local Settings",
        };

        private static IEnumerable<string> ClassEntries(Budget budget) =>
            (budget.Read(Classes, children: true).Children ?? []).Where(name => SafeChild(name) && !InfrastructureClasses.Contains(name));

        private void ScanClasses(Budget budget)
        {
            foreach (var image in identity.Images.Where(SafeChild))
                ScanVerbs(budget, $@"{Classes}\Applications\{image}", image);
            var known = identity.Names.Where(SafeChild).ToArray();
            var entries = known.Concat(ClassEntries(budget).Where(name => !name.StartsWith('.'))).Distinct(Comparer)
                .OrderByDescending(entry => identity.SnapshotId is not null && RegistryProtocolReferences.IsPrivateScheme(entry) &&
                    HasProtocolNamespace(entry));
            foreach (var entry in entries)
            {
                var path = $@"{Classes}\{entry}";
                var linked = ScanVerbs(budget, path);
                var clsid = budget.Read(path + @"\CLSID", select: name => name.Length == 0);
                if (linked || OwnedClsid(budget.Scope, Field(clsid, "")))
                    _linkedClasses.Add((budget.Scope.Machine, entry.ToUpperInvariant()));
                if (linked)
                {
                    var marker = budget.Read(path, select: name => Comparer.Equals(name, "URL Protocol"));
                    if (marker.Values?.Any(value => Comparer.Equals(value.Name, "URL Protocol")) == true)
                    {
                        Add(budget, path, marker, null, RegistryAssociationBasis.CrossReference, RegistryAssociationBasis.Shared);
                        ProveProtocol(budget, entry, path, marker);
                    }
                }
            }
        }

        private void ScanAssociations(Budget budget)
        {
            bool Linked(string name) => _linkedClasses.Contains((budget.Scope.Machine, name.ToUpperInvariant()));
            foreach (var entry in ClassEntries(budget).Where(name => name.StartsWith('.')))
            {
                var path = $@"{Classes}\{entry}";
                ScanVerbs(budget, path);
                var association = budget.Read(path, select: name => name.Length == 0);
                foreach (var value in association.Values ?? [])
                    if (value.Text is [var progId] && Linked(progId))
                        Add(budget, path, association, value, RegistryAssociationBasis.CrossReference, RegistryAssociationBasis.Shared);
                var openWith = path + @"\OpenWithProgids";
                var openWithRead = budget.Read(openWith, select: Linked);
                foreach (var value in openWithRead.Values ?? [])
                    Add(budget, openWith, openWithRead, value, RegistryAssociationBasis.CrossReference, RegistryAssociationBasis.Shared);
            }
        }

        private void ScanShellExtensions(Budget budget)
        {
            foreach (var family in new[] { "Handler", "Filter" })
            {
                var handlers = $@"{Classes}\PROTOCOLS\{family}";
                foreach (var child in (budget.Read(handlers, children: true).Children ?? []).Where(SafeChild))
                {
                    var path = $@"{handlers}\{child}";
                    var read = budget.Read(path, select: name => Comparer.Equals(name, "CLSID"));
                    foreach (var value in read.Values ?? [])
                        if (value.Text is [var guid] && OwnedClsid(budget.Scope, guid))
                            Add(budget, path, read, value, RegistryAssociationBasis.CrossReference, RegistryAssociationBasis.Shared);
                }
            }
            var roots = new[] { "*", "AllFilesystemObjects", "Directory", "Directory\\Background", "Folder", "Drive" };
            foreach (var entry in roots.Concat(ClassEntries(budget)).Distinct(Comparer))
            {
                var path = $@"{Classes}\{entry}";
                if (roots.Contains(entry, Comparer)) ScanVerbs(budget, path);
                var shell = path + @"\shellex";
                foreach (var child in (budget.Read(shell, children: true).Children ?? []).Where(SafeChild))
                {
                    var childPath = $@"{shell}\{child}";
                    ScanHandler(childPath, child);
                    if (!new[] { "ContextMenuHandlers", "PropertySheetHandlers", "DragDropHandlers" }.Contains(child, Comparer)) continue;
                    foreach (var name in (budget.Read(childPath, children: true).Children ?? []).Where(SafeChild))
                        ScanHandler($@"{childPath}\{name}", name);
                }
            }

            void ScanHandler(string path, string name)
            {
                var read = budget.Read(path, select: value => value.Length == 0);
                if (OwnedClsid(budget.Scope, name) && Field(read, "") is null)
                    Add(budget, path, read, null, RegistryAssociationBasis.CrossReference, RegistryAssociationBasis.Shared);
                foreach (var value in read.Values ?? [])
                    if (value.Text is [var guid] && OwnedClsid(budget.Scope, guid))
                        Add(budget, path, read, value, RegistryAssociationBasis.CrossReference, RegistryAssociationBasis.Shared);
            }
        }

        private bool ScanVerbs(Budget budget, string path, string? applicationImage = null)
        {
            var shell = path + @"\shell";
            var verbs = budget.Read(shell, children: true);
            var found = false;
            foreach (var verb in (verbs.Children ?? []).Where(SafeChild))
            {
                var verbPath = $@"{shell}\{verb}";
                var command = verbPath + @"\command";
                var read = budget.Read(command, select: name => name.Length == 0 || Comparer.Equals(name, "DelegateExecute"));
                var exclusiveCommand = applicationImage is not null && read.TotalValues == 1 &&
                    read.Values is [{ Name.Length: 0, Text: [var commandText] } value] &&
                    Comparer.Equals(Path.GetFileName(CommandPath(commandText, value.Type == 2)), applicationImage);
                found |= ReadReferences(budget, command, read, shared: true, allowNarrow: exclusiveCommand);
                AddHandlers(command, read);
                AddHandlers(verbPath, budget.Read(verbPath, select: name => Comparer.Equals(name, "ExplorerCommandHandler") ||
                    Comparer.Equals(name, "DelegateExecute")));
            }
            return found;

            void AddHandlers(string key, RegistryInvestigationRead read)
            {
                foreach (var value in read.Values ?? [])
                    if (value.Text is [var guid] && OwnedClsid(budget.Scope, guid))
                        found |= Add(budget, key, read, value, RegistryAssociationBasis.CrossReference, RegistryAssociationBasis.Shared);
            }
        }

        private bool OwnedClsid(RegistryInvestigationScope scope, string? id)
        {
            if (!Guid.TryParseExact(id, "B", out var guid)) return false;
            // A shared class can refer to either redirected COM view. Conflicting observed servers defeat the inference.
            return _ownedCom.Any(item => item.Machine == scope.Machine && item.Id == guid) &&
                !_otherCom.Any(item => item.Id == guid && (item.Machine == scope.Machine || scope.Machine));
        }

        private void ScanMsi(Budget budget)
        {
            var context = identity.MsiContext;
            if (identity.ProductIds.Count == 0 || (budget.Scope.Machine
                ? context is not (0 or WindowsMsiInventory.Machine) : context == WindowsMsiInventory.Machine))
            {
                budget.NotApplicable();
                return;
            }
            foreach (var code in identity.ProductIds.Where(code => code.Length == 32))
            {
                var root = budget.Scope.Machine ? $@"{Classes}\Installer\Products\{code}" : $@"SOFTWARE\Microsoft\Installer\Products\{code}";
                var read = budget.Read(root, select: _ => false);
                Add(budget, root, read, null, RegistryAssociationBasis.ProductCode, RegistryAssociationBasis.Restricted);
                if (!budget.Scope.Machine) continue;
                var properties = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData\S-1-5-18\Products\{code}\InstallProperties";
                var installed = budget.Read(properties, select: ReferenceValues.Contains);
                Add(budget, properties, installed, null, RegistryAssociationBasis.ProductCode, RegistryAssociationBasis.Restricted);
            }
        }

        private void ScanMsix(Budget budget)
        {
            if (identity.PackageIds.Count == 0)
            {
                budget.NotApplicable();
                return;
            }
            var root = Classes + @"\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository";
            foreach (var identityName in identity.PackageIds)
                foreach (var kind in new[] { "Packages", "Families" })
                {
                    var path = $@"{root}\{kind}\{identityName}";
                    Add(budget, path, budget.Read(path), null, RegistryAssociationBasis.Package, RegistryAssociationBasis.Restricted);
                }
        }

        private void ScanServices(Budget budget)
        {
            // Use the live control-set mapping via the registry reader's physical path verification.
            var selector = budget.Read(@"SYSTEM\Select", select: name => Comparer.Equals(name, "Current"));
            var root = selector.Values?.FirstOrDefault()?.Number is > 0 and <= 999 and var set ? $@"SYSTEM\ControlSet{set:000}\Services" : null;
            if (root is null)
            {
                budget.Issues.Add(RegistryInvestigationIssue.Unavailable);
                return;
            }

            foreach (var service in (budget.Read(root, children: true).Children ?? []).Where(SafeChild))
            {
                var path = $@"{root}\{service}";
                var image = budget.Read(path, select: name => Comparer.Equals(name, "ImagePath"));
                if (ReadReferences(budget, path, image, shared: true, restricted: true))
                {
                    budget.Check();
                    var state = owner._reader.ReadServiceState(service);
                    var key = (image.PhysicalPath!, "ImagePath");
                    var finding = _findings[key];
                    var device = string.Equals(Path.GetExtension(finding.ReferencePath), ".sys", StringComparison.OrdinalIgnoreCase) &&
                        budget.Read(path + @"\Enum", select: name => Comparer.Equals(name, "Count"))
                            .Values?.FirstOrDefault()?.Number is > 0;
                    _findings[key] = finding with { ServiceState = state, DeviceAssociation = device };
                }
                var parameters = path + @"\Parameters";
                ReadReferences(budget, parameters, budget.Read(parameters, select: name => Comparer.Equals(name, "ServiceDll")),
                    shared: true, restricted: true);
            }
        }

        private void ScanTasks(Budget budget)
        {
            const string tree = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tree";
            // TaskCache actions are opaque. A prior SID-matched scheduler observation only locates a live registration.
            if (!identity.History.Any(item => item.Kind == ResidueIdentityKind.Task))
            {
                budget.NotApplicable();
                return;
            }
            foreach (var item in identity.History.Where(item => item.Kind == ResidueIdentityKind.Task))
            {
                var name = item.Location.TrimStart('\\');
                if (name.Length > 512 || !name.Split('\\').All(SafeChild)) continue;
                var path = $@"{tree}\{name}";
                var read = budget.Read(path, select: value => Comparer.Equals(value, "Id"));
                if (!Guid.TryParseExact(Field(read, "Id"), "B", out var guid)) continue;
                var task = $@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tasks\{guid:B}";
                var registration = budget.Read(task, select: value => Comparer.Equals(value, "Path"));
                if (Comparer.Equals(Field(registration, "Path"), "\\" + name))
                {
                    if (Add(budget, path, read, null, RegistryAssociationBasis.Historical, RegistryAssociationBasis.Restricted))
                    {
                        var key = (read.PhysicalPath!, (string?)null);
                        _findings[key] = _findings[key] with { ReferencePath = item.Target };
                    }
                }
            }
        }

        private static string Leaf(string path) => path[(path.LastIndexOf('\\') + 1)..];
        private static string? Field(RegistryInvestigationRead read, string name) =>
            read.Values?.FirstOrDefault(value => Comparer.Equals(value.Name, name))?.Text is [var text] ? text : null;
        private static bool Expand(RegistryInvestigationRead read, string name) =>
            read.Values?.FirstOrDefault(value => Comparer.Equals(value.Name, name))?.Type == 2;
    }
}
