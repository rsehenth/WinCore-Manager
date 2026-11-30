using System.Security.AccessControl;
using System.Security.Principal;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

/// <summary>
/// Regressões da política de ACL da execução elevada: direitos efetivos do usuário não elevado,
/// distinção entre atributos/EA e capacidades de substituição, coerência entre triagem e
/// pré-consentimento e comportamento do lote com entradas recusadas.
/// </summary>
public class MachineUninstallAclPolicyTests
{
    private const string Administrators = "S-1-5-32-544";
    private const string Users = "S-1-5-32-545";
    private const string AuthenticatedUsers = "S-1-5-11";
    private const string Everyone = "S-1-1-0";
    private const string UntrustedUser = "S-1-5-21-1204518804-355782286-1400184076-1001";

    // Máscaras da política (MachineUninstallPolicy): ChangeSecurityOrDelete + capacidades.
    private const uint ChangeSecurityOrDelete = 0xD0000;
    private const uint ExeWriteFile = ChangeSecurityOrDelete | 0x116; // conteúdo, ACL, dono, delete, atributos, EA
    private const uint RegistryWrite = ChangeSecurityOrDelete | 0x6; // SET_VALUE, CREATE_SUB_KEY
    private const uint ImmediateFolder = ChangeSecurityOrDelete | 0x40 | 0x6; // DELETE_CHILD + criar entradas
    private const uint AncestorFolder = ChangeSecurityOrDelete | 0x40; // DELETE_CHILD

    private const uint FileWriteData = 0x2;
    private const uint FileAppendData = 0x4;
    private const uint FileWriteEa = 0x10;
    private const uint DeleteChild = 0x40;
    private const uint FileWriteAttributes = 0x100;
    private const uint Delete = 0x00010000;
    private const uint WriteDac = 0x00040000;
    private const uint GenericWrite = 0x40000000;
    private const uint ReadAndExecute = 0x1200A9;
    private const uint FullControl = 0x1F01FF;
    private const uint Modify = 0x1301BF;

    private static RawSecurityDescriptor Descriptor(string ownerSid,
        params (string Sid, AccessControlType Type, uint Mask, InheritanceFlags Inheritance, PropagationFlags Propagation)[] aces)
    {
        var acl = new RawAcl(revision: 2, aces.Length);
        var index = 0;
        foreach (var (sid, type, mask, inheritance, propagation) in aces)
        {
            // Os valores numéricos de InheritanceFlags coincidem com OBJECT/CONTAINER_INHERIT;
            // PropagationFlags desloca dois bits para NO_PROPAGATE (0x4) e INHERIT_ONLY (0x8).
            var flags = (AceFlags)((int)inheritance | ((int)propagation << 2));
            acl.InsertAce(index++, new CommonAce(flags,
                type == AccessControlType.Allow ? AceQualifier.AccessAllowed : AceQualifier.AccessDenied,
                unchecked((int)mask), new SecurityIdentifier(sid), isCallback: false, null));
        }
        var owner = new SecurityIdentifier(ownerSid);
        return new RawSecurityDescriptor(ControlFlags.DiscretionaryAclPresent, owner, owner, null, acl);
    }

    private static (string, AccessControlType, uint, InheritanceFlags, PropagationFlags) Allow(
        string sid, uint mask, InheritanceFlags inheritance = InheritanceFlags.None) =>
        (sid, AccessControlType.Allow, mask, inheritance, PropagationFlags.None);

    private static (string, AccessControlType, uint, InheritanceFlags, PropagationFlags) Deny(
        string sid, uint mask) => (sid, AccessControlType.Deny, mask, InheritanceFlags.None, PropagationFlags.None);

    private static (string, AccessControlType, uint, InheritanceFlags, PropagationFlags) InheritOnlyAllow(
        string sid, uint mask) => (sid, AccessControlType.Allow, mask,
        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.InheritOnly);

    private static RawSecurityDescriptor AdministeredFolder(
        params (string, AccessControlType, uint, InheritanceFlags, PropagationFlags)[] aces) => Descriptor(Administrators, aces);

    private static bool FolderIsProtected(bool immediate, RawSecurityDescriptor folder, bool reparse = false) =>
        MachineUninstallPolicy.IsProtectedImageChain(
        [
            new(folder, IsImmediate: immediate, IsReparsePoint: reparse),
            new(AdministeredFolder(Allow(Administrators, FullControl)), IsImmediate: false, IsReparsePoint: false),
        ]);

    private static InstalledProgram MachineProgram(string name, string key, string uninstallString, ProgramKind kind,
        Guid? msiProductCode = null, string? installLocation = null) => new()
    {
        Name = name,
        Publisher = "WinCore Test Fixture",
        Origin = "HKLM",
        RegistryKeyName = key,
        RegistryPath = $@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{key}",
        Kind = kind,
        UninstallString = uninstallString,
        MsiProductCode = msiProductCode ?? Guid.Empty,
        InstallLocation = installLocation ?? string.Empty,
    };

    // 1. FILE_WRITE_ATTRIBUTES isolado em ancestral, sem capacidade de substituição: permitido.
    [Fact]
    public void Ancestor_granting_only_write_attributes_stays_protected()
    {
        var ancestor = AdministeredFolder(
            Allow(Administrators, FullControl),
            Allow(Users, FileWriteAttributes));
        Assert.True(FolderIsProtected(immediate: false, ancestor));
        Assert.Equal(AncestorFolder, ChangeSecurityOrDelete | DeleteChild);
    }

    // 2. FILE_WRITE_EA isolado em ancestral, sem capacidade de substituição: permitido.
    [Fact]
    public void Ancestor_granting_only_write_extended_attributes_stays_protected()
    {
        var ancestor = AdministeredFolder(
            Allow(Administrators, FullControl),
            Allow(Users, FileWriteEa));
        Assert.True(FolderIsProtected(immediate: false, ancestor));
    }

    // 3. Diretório gravável por usuários comuns: bloqueado quando permite substituição ou
    //    redirecionamento; a concessão de atributos/EA da ProgramData padrão continua protegida.
    [StandardUserFact]
    public void Writable_directory_is_blocked_only_when_it_enables_replacement_or_redirection()
    {
        // A ACL padrão de C:\ProgramData (usuários criam entradas e alteram atributos/EA) não
        // substitui componentes existentes da cadeia: o falso bloqueio rc.2 fica proibido.
        var programDataDefault = AdministeredFolder(
            Allow(Administrators, FullControl),
            Allow(Users, FileWriteData | FileAppendData | FileWriteEa | FileWriteAttributes));
        Assert.True(FolderIsProtected(immediate: false, programDataDefault));

        // Apagar ou renomear componentes da cadeia e reescrever a ACL: bloqueado.
        Assert.False(FolderIsProtected(immediate: false, AdministeredFolder(Allow(Users, Delete))));
        Assert.False(FolderIsProtected(immediate: false, AdministeredFolder(Allow(Users, DeleteChild))));
        Assert.True(FolderIsProtected(immediate: false, AdministeredFolder(Allow(Users, GenericWrite))));
        Assert.False(FolderIsProtected(immediate: true, AdministeredFolder(Allow(Users, GenericWrite))));
        Assert.False(FolderIsProtected(immediate: false, AdministeredFolder(Allow(Users, 0x10000000)))); // GENERIC_ALL
        Assert.False(FolderIsProtected(immediate: false, AdministeredFolder(Allow(Users, WriteDac))));
        Assert.False(FolderIsProtected(immediate: false, AdministeredFolder(Allow(Users, Modify))));

        // A negação universal neutraliza a concessão equivalente quando aparece primeiro.
        Assert.True(FolderIsProtected(immediate: false, AdministeredFolder(
            Deny(Everyone, Delete),
            Allow(Users, Delete))));

        // ACE herdada (inherit-only) não se aplica à própria pasta.
        Assert.True(FolderIsProtected(immediate: false, AdministeredFolder(InheritOnlyAllow(Users, Delete | GenericWrite))));

        // Pasta imediata: criar entradas permite plantio de biblioteca ao lado do executável
        // que será elevado — permanece bloqueado mesmo sem substituição.
        Assert.False(FolderIsProtected(immediate: true, AdministeredFolder(Allow(Users, FileWriteData | FileAppendData))));
        Assert.False(FolderIsProtected(immediate: true,
            AdministeredFolder(Allow(Users, FileWriteData | FileAppendData | FileWriteEa | FileWriteAttributes))));

        // Pasta imediata com leitura e execução apenas: protegida.
        Assert.True(FolderIsProtected(immediate: true, AdministeredFolder(Allow(Users, ReadAndExecute))));
    }

    // 4. Executável modificável: bloqueado.
    [StandardUserFact]
    public void Modifiable_executable_image_is_refused()
    {
        Assert.False(MachineUninstallPolicy.IsAdministratorControlled(
            AdministeredFolder(Allow(Users, FileWriteData)), ExeWriteFile));
        Assert.False(MachineUninstallPolicy.IsAdministratorControlled(
            AdministeredFolder(Allow(Users, Modify)), ExeWriteFile));
        Assert.False(MachineUninstallPolicy.IsAdministratorControlled(
            AdministeredFolder(Allow(UntrustedUser, FullControl)), ExeWriteFile));
        // A proteção do executável em si mantém a máscara integral: alterar atributos ou EA
        // do arquivo não muda o conteúdo, mas a concessão a não confiáveis permanece recusada.
        Assert.False(MachineUninstallPolicy.IsAdministratorControlled(
            AdministeredFolder(Allow(Users, FileWriteAttributes | FileWriteEa)), ExeWriteFile));
    }

    // 5. Chave de desinstalação modificável por usuário não elevado: bloqueada.
    [StandardUserFact]
    public void User_writable_uninstall_key_is_blocked_and_denies_are_respected()
    {
        Assert.False(MachineUninstallPolicy.IsAdministratorControlled(
            AdministeredFolder(Allow(Users, FileWriteData)), RegistryWrite, registry: true));
        Assert.False(MachineUninstallPolicy.IsAdministratorControlled(
            AdministeredFolder(Allow(Users, FileAppendData)), RegistryWrite, registry: true));
        Assert.False(MachineUninstallPolicy.IsAdministratorControlled(
            AdministeredFolder(Allow(AuthenticatedUsers, FileWriteData | FileAppendData)), RegistryWrite, registry: true));
        Assert.False(MachineUninstallPolicy.IsAdministratorControlled(
            AdministeredFolder(Allow(Users, GenericWrite)), RegistryWrite, registry: true));

        // A negação aplicável só impede a concessão se vier primeiro.
        Assert.True(MachineUninstallPolicy.IsAdministratorControlled(AdministeredFolder(
            Deny(Everyone, FileWriteData), Allow(Users, FileWriteData)), RegistryWrite, registry: true));
        Assert.True(MachineUninstallPolicy.IsAdministratorControlled(AdministeredFolder(
            Deny(Users, FileWriteData), Allow(Users, FileWriteData)), RegistryWrite, registry: true));

        // Negação de grupo de escopo incerto não enfraquece a concessão para os demais membros.
        Assert.False(MachineUninstallPolicy.IsAdministratorControlled(AdministeredFolder(
            Deny(UntrustedUser, FileWriteData), Allow(Users, FileWriteData)), RegistryWrite, registry: true));
    }

    [StandardUserFact]
    public void Explicit_allow_precedes_inherited_deny_for_the_same_right()
    {
        var descriptor = AdministeredFolder(Allow(Users, FileWriteData), Deny(Everyone, FileWriteData));
        descriptor.DiscretionaryAcl![1].AceFlags |= AceFlags.Inherited;

        Assert.False(MachineUninstallPolicy.IsAdministratorControlled(descriptor, RegistryWrite, registry: true));
        Assert.False(MachineUninstallPolicy.IsAdministratorControlled(descriptor, ExeWriteFile));
    }

    [StandardUserFact]
    public void Separate_aces_grant_remaining_write_rights_in_order()
    {
        var descriptor = AdministeredFolder(
            Deny(Users, FileWriteData), Allow(Users, FileWriteData), Allow(Users, FileAppendData));
        Assert.False(MachineUninstallPolicy.IsAdministratorControlled(descriptor, RegistryWrite, registry: true));

        descriptor.DiscretionaryAcl![2] = new CommonAce(AceFlags.InheritOnly | AceFlags.ContainerInherit,
            AceQualifier.AccessAllowed, (int)FileAppendData, new SecurityIdentifier(Users), false, null);
        Assert.True(MachineUninstallPolicy.IsAdministratorControlled(descriptor, RegistryWrite, registry: true));
    }

    [StandardUserFact]
    public void Native_access_check_agrees_for_standard_token_and_ordered_aces()
    {
        using var token = MachineUninstallAcl.OpenStandardToken();
        using var identity = new WindowsIdentity(token.DangerousGetHandle());
        var sid = Assert.IsType<SecurityIdentifier>(identity.User).Value;
        Assert.False(new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator));

        var explicitAllow = AdministeredFolder(Allow(sid, FileWriteData), Deny(Everyone, FileWriteData));
        explicitAllow.DiscretionaryAcl![1].AceFlags |= AceFlags.Inherited;
        Check(explicitAllow, FileWriteData, allowed: true);
        Check(AdministeredFolder(Deny(Everyone, FileWriteData), Allow(sid, FileWriteData)),
            FileWriteData, allowed: false);
        Check(AdministeredFolder(Deny(UntrustedUser, FileWriteData), Allow(sid, FileWriteData)),
            FileWriteData, allowed: true);
        Check(AdministeredFolder(Allow(sid, FileWriteData), Allow(sid, FileAppendData)),
            FileWriteData | FileAppendData, allowed: true);
        Check(AdministeredFolder(InheritOnlyAllow(sid, FileWriteData)), FileWriteData, allowed: false);
        Check(AdministeredFolder(Allow(Administrators, FileWriteData)), FileWriteData, allowed: false);

        void Check(RawSecurityDescriptor descriptor, uint requested, bool allowed)
        {
            var bytes = new byte[descriptor.BinaryLength];
            descriptor.GetBinaryForm(bytes, 0);
            var genericMapping = new uint[] { 0x120089, 0x120116, 0x1200A0, 0x1F01FF };
            var privileges = new byte[256];
            uint length = (uint)privileges.Length;
            Assert.True(AccessCheck(bytes, token, requested, genericMapping, privileges, ref length,
                out var granted, out var accessStatus), $"AccessCheck error {Marshal.GetLastWin32Error()}");
            Assert.Equal(allowed, accessStatus);
            Assert.Equal(allowed ? requested : 0u, granted & requested);
            Assert.Equal(!allowed, MachineUninstallPolicy.IsAdministratorControlled(descriptor, requested));
        }
    }

    [Fact]
    public void Ambiguous_descriptors_are_refused_and_an_empty_dacl_with_trusted_owner_is_protected()
    {
        var trusted = new SecurityIdentifier(Administrators);
        Assert.False(MachineUninstallPolicy.IsAdministratorControlled(
            new RawSecurityDescriptor(ControlFlags.DiscretionaryAclPresent, trusted, trusted, null, null), ExeWriteFile));
        Assert.False(MachineUninstallPolicy.IsAdministratorControlled(
            new RawSecurityDescriptor(ControlFlags.None, trusted, trusted, null, null), ExeWriteFile));
        Assert.True(MachineUninstallPolicy.IsAdministratorControlled(AdministeredFolder(), ExeWriteFile));
        Assert.False(MachineUninstallPolicy.IsAdministratorControlled(Descriptor(UntrustedUser), ExeWriteFile));

        var callback = AdministeredFolder();
        callback.DiscretionaryAcl!.InsertAce(0, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed,
            (int)FileWriteData, new SecurityIdentifier(Users), isCallback: true, null));
        Assert.False(MachineUninstallPolicy.IsAdministratorControlled(callback, ExeWriteFile));
        callback.DiscretionaryAcl[0].AceFlags = AceFlags.InheritOnly | AceFlags.ContainerInherit;
        Assert.True(MachineUninstallPolicy.IsAdministratorControlled(callback, ExeWriteFile));
    }

    [StandardUserFact]
    public void Read_only_conditional_ace_does_not_interfere_with_native_write_checks()
    {
        var descriptor = new RawSecurityDescriptor(
            "O:BAG:BAD:(XA;;0x1200a9;;;BU;(WIN://SYSAPPID Contains \"WinCore.Fixture\"))(D;;0x2;;;WD)(A;;0x2;;;BU)");
        Assert.True(MachineUninstallPolicy.IsAdministratorControlled(descriptor, ExeWriteFile));
        Assert.True(FolderIsProtected(immediate: true, descriptor));

        var acl = descriptor.DiscretionaryAcl!;
        acl.RemoveAce(1);
        Assert.False(MachineUninstallPolicy.IsAdministratorControlled(descriptor, ExeWriteFile));
    }

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AccessCheck(byte[] descriptor, SafeAccessTokenHandle impersonationToken,
        uint requested, uint[] genericMapping, [Out] byte[] privileges, ref uint privilegesLength, out uint granted,
        [MarshalAs(UnmanagedType.Bool)] out bool accessStatus);

    // 6. Reparse point inseguro: bloqueado.
    [Fact]
    public void Chain_component_with_reparse_point_is_refused()
    {
        var clean = AdministeredFolder(Allow(Administrators, FullControl));
        Assert.False(FolderIsProtected(immediate: false, clean, reparse: true));
        Assert.False(FolderIsProtected(immediate: true, clean, reparse: true));
        Assert.True(FolderIsProtected(immediate: false, clean));
    }

    // 7. MSI legítimo: permanece elegível.
    [Fact]
    public void Legitimate_msi_image_and_plan_remain_eligible()
    {
        var msiexec = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
        Assert.True(MachineUninstallPolicy.IsProtectedUninstallImage(msiexec));

        var productCode = new Guid("B38D5D5A-0000-4000-8000-000000000001");
        var program = MachineProgram("Synthetic Msi", "WinCoreSyntheticMsi",
            $"MsiExec.exe /I{productCode:B}", ProgramKind.Msi, productCode);
        var plan = new UninstallPlanner().CreatePlan(program, silentPreferred: false);
        Assert.True(plan.IsExecutable, plan.NotExecutableReason);
        Assert.True(MachineUninstallPolicy.IsMachine(program));
        var executor = new ProcessUninstallExecutor(_ => true,
            _ => throw new InvalidOperationException("must not launch"), _ => true);
        Assert.Null(executor.GetLaunchRestriction(plan));
        Assert.Null(executor.PrepareForConsent(plan));
        Assert.NotNull(plan.ApprovedImage);
        Assert.False(plan.ConsentGranted);
    }

    // 8. Triagem e pré-consentimento: classificação coerente (a mesma política nas duas etapas).
    [StandardUserFact]
    public void Selection_and_consent_classify_the_same_plan_identically()
    {
        var directory = Directory.CreateTempSubdirectory("wincore-acl-coherence-");
        try
        {
            var msiexec = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
            var copy = Path.Combine(directory.FullName, "staged.exe");
            File.Copy(msiexec, copy);
            var program = MachineProgram("Synthetic Coherence", "WinCoreCoherence", $"\"{copy}\" /S",
                ProgramKind.Executable);
            var plan = new UninstallPlanner().CreatePlan(program, silentPreferred: false);
            Assert.True(plan.IsExecutable, plan.NotExecutableReason);
            var executor = new ProcessUninstallExecutor(_ => true,
                _ => throw new InvalidOperationException("must not launch"), _ => true);

            var selection = executor.GetLaunchRestriction(plan);
            var consent = executor.PrepareForConsent(plan);
            Assert.Equal(LocalizationService.Source("Uninstaller.UnprotectedImage"), selection);
            Assert.Equal(selection, consent);
            Assert.Null(plan.ApprovedImage);

            // Na imagem protegida as duas etapas elegem o mesmo plano (MSI legítimo: msiexec).
            var productCode = new Guid("B38D5D5A-0000-4000-8000-000000000003");
            var protectedProgram = MachineProgram("Synthetic Coherence Msi", "WinCoreCoherenceMsi",
                $"MsiExec.exe /I{productCode:B}", ProgramKind.Msi, productCode);
            var protectedPlan = new UninstallPlanner().CreatePlan(protectedProgram, silentPreferred: false);
            Assert.Null(executor.GetLaunchRestriction(protectedPlan));
            Assert.Null(executor.PrepareForConsent(protectedPlan));
            Assert.NotNull(protectedPlan.ApprovedImage);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    // 9. Lote misto: a entrada insegura é identificada, não executa e não cancela as válidas.
    [Fact]
    public async Task Mixed_batch_only_stops_the_refused_entry_and_runs_the_valid_ones()
    {
        await WpfTestThread.Run(async () =>
        {
            using var lab = new TwoProductLab();
            var model = await lab.LoadAsync();
            Assert.All(model.Catalog, row => Assert.True(row.CanSelect, row.SelectionHelp ?? string.Empty));

            lab.MsiRegistrationMatches = false;
            model.AllSelected = true;
            Assert.Equal(2, model.SelectedCount);
            model.ConfirmHandler = request =>
            {
                // A entrada recusada não chega à confirmação; o lote segue com a válida.
                Assert.Same(lab.ExecutableProduct, Assert.Single(request.Programs));
                return Task.FromResult(true);
            };
            await model.UninstallSelectedCommand.ExecuteAsync(null);

            Assert.False(File.Exists(lab.ExecutableInstalled));
            Assert.Equal(HistoryStatus.Success, Assert.Single(lab.History.Records).Status);
            var row = Assert.Single(model.Catalog, entry => ReferenceEquals(entry.Program, lab.MsiProduct));
            Assert.False(row.IsSelected);
            Assert.False(row.CanSelect);
            Assert.Equal(LocalizationService.Source("Uninstaller.MsiContextUnverified"), row.UnavailableReason);
            Assert.Equal(1, lab.ElevationRequests);
        });
    }

    // 10. Alteração da origem após o consentimento: execução recusada.
    [Fact]
    public async Task Image_content_changed_after_consent_refuses_execution()
    {
        await WpfTestThread.Run(async () =>
        {
            using var lab = new SingleFixtureLab(behavior: "remove");
            var plan = lab.PrepareExecutablePlan();
            Assert.True(plan.PreparedForConsent);
            Assert.NotNull(plan.ApprovedImage);

            // Mesmo caminho: o conteúdo muda e a identidade/digest divergem da origem aprovada.
            var bytes = await File.ReadAllBytesAsync(lab.Image);
            bytes[^1] ^= 0xFF;
            await File.WriteAllBytesAsync(lab.Image, bytes);
            plan.ConsentGranted = true;

            var result = await lab.Executor.ExecuteAsync(plan, null, CancellationToken.None);
            Assert.Equal(UninstallOutcome.NotExecutable, result.Outcome);
            Assert.Equal(LocalizationService.Source("Message.Uninstaller.ImageChanged"), result.Message);
            Assert.Equal(0, lab.ElevationRequests);
            Assert.True(File.Exists(lab.ExecutableInstalled));
            Assert.Empty(lab.History.Records);
        });
    }

    /// <summary>Laboratório com um produto EXE e um produto MSI de máquina, com registros
    /// independentes para simular mudança de estado entre a seleção e o consentimento.</summary>
    private sealed class TwoProductLab : IDisposable,
        IProgramInventoryService
    {
        private readonly string _directory = Directory.CreateTempSubdirectory("wincore-acl-batch-").FullName;
        private readonly UninstallersViewModel _model;

        internal InstalledProgram ExecutableProduct { get; }
        internal InstalledProgram MsiProduct { get; }
        internal ProcessUninstallExecutor Executor { get; }
        internal FakeHistoryService History { get; } = new();
        internal string ExecutableInstalled { get; }
        internal int ElevationRequests { get; private set; }
        internal bool MsiRegistrationMatches { get; set; } = true;

        internal TwoProductLab()
        {
            foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "WinGetFixture")))
                File.Copy(file, Path.Combine(_directory, Path.GetFileName(file)));
            var image = Path.Combine(_directory, "Uninstall.exe");
            File.Move(Path.Combine(_directory, "WinGetFixture.exe"), image);
            ExecutableInstalled = Path.Combine(_directory, "synthetic-registration");
            File.WriteAllText(ExecutableInstalled, "marker");
            var arguments = "uninstall-fixture remove";
            ExecutableProduct = MachineProgram("Synthetic Executable", "WinCoreSyntheticExe",
                $"\"{image}\" {arguments}", ProgramKind.Executable, installLocation: _directory);
            var productCode = new Guid("B38D5D5A-0000-4000-8000-000000000002");
            MsiProduct = MachineProgram("Synthetic Msi Batch", "WinCoreSyntheticMsiBatch",
                $"MsiExec.exe /I{productCode:B}", ProgramKind.Msi, productCode, _directory);
            var settings = new IsolatedAclSettings(Path.Combine(_directory, "data"));
            var boot = DateTime.UtcNow.AddDays(-1).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var store = new WinGetInterruptionStore(settings.DataDirectory, () => boot);
            var planner = new UninstallPlanner();
            Executor = new ProcessUninstallExecutor(image, arguments, isPrivileged: true,
                plan => plan.Method == UninstallMethod.Msi
                    ? MsiRegistrationMatches
                    : MachineUninstallPolicy.IsExplicitCommand(ExecutableProduct.UninstallString,
                        plan.ExecutablePath, plan.Arguments),
                _ => ElevationRequests++,
                _ => File.Exists(ExecutableInstalled));
            _model = new UninstallersViewModel(this, planner, new(planner, Executor, History), new FakeResidueAnalysisService())
            {
                TryReservePackageChange = (PackageChangeKind kind, string target, out PackageChangeReservation? reservation) =>
                {
                    reservation = new PackageChangeReservation(store.BeginExternal(kind, target), () => { });
                    return true;
                },
            };
        }

        internal async Task<UninstallersViewModel> LoadAsync()
        {
            await _model.LoadCommand.ExecuteAsync(null);
            return _model;
        }

        public Task<IReadOnlyList<InstalledProgram>> GetInstalledProgramsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<InstalledProgram>>(File.Exists(ExecutableInstalled)
                ? [ExecutableProduct, MsiProduct]
                : [MsiProduct]);

        public void Dispose()
        {
            for (var retry = 0; ; retry++)
            {
                try
                {
                    Directory.Delete(_directory, recursive: true);
                    return;
                }
                catch (Exception error) when (retry < 16 && error is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(50);
                }
            }
        }
    }

    /// <summary>Laboratório de fixture único para o plano executável de máquina.</summary>
    private sealed class SingleFixtureLab : IDisposable
    {
        private readonly string _directory = Directory.CreateTempSubdirectory("wincore-acl-consent-").FullName;

        internal string Image { get; private set; } = "";
        internal ProcessUninstallExecutor Executor { get; }
        internal FakeHistoryService History { get; } = new();
        internal string ExecutableInstalled { get; }
        internal int ElevationRequests { get; private set; }
        internal UninstallPlan Plan { get; }

        internal SingleFixtureLab(string behavior)
        {
            foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "WinGetFixture")))
                File.Copy(file, Path.Combine(_directory, Path.GetFileName(file)));
            var image = Path.Combine(_directory, "Uninstall.exe");
            File.Move(Path.Combine(_directory, "WinGetFixture.exe"), image);
            Image = image;
            ExecutableInstalled = Path.Combine(_directory, "synthetic-registration");
            File.WriteAllText(ExecutableInstalled, "marker");
            var arguments = $"uninstall-fixture {behavior}";
            var product = MachineProgram("Synthetic Consent", "WinCoreSyntheticConsent",
                $"\"{image}\" {arguments}", ProgramKind.Executable, installLocation: _directory);
            Executor = new ProcessUninstallExecutor(image, arguments, isPrivileged: true,
                plan => MachineUninstallPolicy.IsExplicitCommand(product.UninstallString,
                    plan.ExecutablePath, plan.Arguments),
                _ => ElevationRequests++,
                _ => File.Exists(ExecutableInstalled));
            Plan = new UninstallPlanner().CreatePlan(product, silentPreferred: false);
        }

        internal UninstallPlan PrepareExecutablePlan()
        {
            Assert.Null(Executor.PrepareForConsent(Plan));
            return Plan;
        }

        public void Dispose()
        {
            for (var retry = 0; ; retry++)
            {
                try
                {
                    Directory.Delete(_directory, recursive: true);
                    return;
                }
                catch (Exception error) when (retry < 16 && error is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(50);
                }
            }
        }
    }

    private sealed class IsolatedAclSettings(string directory) : ISettingsService
    {
        public AppSettings Settings { get; } = new();
        public string DataDirectory => directory;
        public string HistoryDatabasePath => Path.Combine(directory, "history.db");
        public void Save() { }
    }
}
