// Dados SINTÉTICOS. Nomes de produtos reais aparecem só como exemplo; versões, estados e datas são inventados.
// Os ícones "reais" mostrados vêm de executáveis do próprio Windows (existem em qualquer instalação).
using System.IO;
using static NebulaFeatures.Text;

namespace NebulaFeatures;

public enum Scenario { Normal, Empty, Loading, Error }

public static class SampleData
{
    private static readonly DateTime Now = new(2026, 11, 27, 14, 30, 0);

    private static string Windows(string relative) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), relative);

    private static readonly string Notepad = Windows(@"System32\notepad.exe");

    // ── Central de Apps ──

    public static AppHubViewModel AppHub(Scenario scenario = Scenario.Normal)
    {
        string browsers = Of("Navegadores", "Browsers"), media = Of("Mídia", "Media"), dev = Of("Desenvolvimento", "Development"),
            tools = Of("Utilitários", "Utilities"), system = Of("Componentes do sistema", "System components");
        HubApp A(string id, string name, string publisher, string category, string pt, string en, string? installed = null,
            string? icon = null, bool manual = false) => new()
        {
            Id = id, Name = name, Publisher = publisher, Category = category, Description = Of(pt, en),
            Installed = installed is not null, Version = installed, IconPath = icon, ManualOnly = manual,
        };
        HubApp[] apps =
        [
            A("Mozilla.Firefox", "Mozilla Firefox", "Mozilla", browsers, "Navegador de código aberto.", "Open-source browser."),
            A("Google.Chrome", "Google Chrome", "Google", browsers, "Navegador com sincronização por conta.", "Browser with account sync.", "142.0"),
            A("Brave.Brave", "Brave", "Brave Software", browsers, "Navegador com bloqueio de rastreadores.", "Browser with tracker blocking."),
            A("VideoLAN.VLC", "VLC media player", "VideoLAN", media, "Reproduz a maioria dos formatos de vídeo e áudio.", "Plays most video and audio formats."),
            A("OBSProject.OBSStudio", "OBS Studio", "OBS Project", media, "Gravação e transmissão de tela.", "Screen recording and streaming."),
            A("artcraft", "ArtCraft", "ArtCraft", media, "Sem pacote no WinGet: abre a página oficial.", "No WinGet package: opens the official page.", manual: true),
            A("Git.Git", "Git", "The Git Development Community", dev, "Controle de versão distribuído.", "Distributed version control.", "2.52.0"),
            A("Microsoft.VisualStudioCode", "Visual Studio Code", "Microsoft", dev, "Editor de código com extensões.", "Code editor with extensions."),
            A("OpenJS.NodeJS.LTS", "Node.js LTS", "OpenJS Foundation", dev, "Ambiente de execução JavaScript.", "JavaScript runtime."),
            A("7zip.7zip", "7-Zip", "Igor Pavlov", tools, "Compacta e extrai arquivos.", "Compresses and extracts files.", "25.01"),
            A("Microsoft.WindowsTerminal", "Windows Terminal", "Microsoft", tools, "Abas para PowerShell, Prompt e WSL.", "Tabs for PowerShell, Command Prompt and WSL."),
            A("Microsoft.Notepad", Of("Bloco de Notas", "Notepad"), "Microsoft", tools, "Editor de texto simples.", "Plain text editor.", "11.2510", Notepad),
            A("Microsoft.DotNet.DesktopRuntime.10", ".NET Desktop Runtime 10", "Microsoft", system, "Necessário para aplicativos .NET 10.", "Required by .NET 10 apps.", "10.0.0"),
            A("Microsoft.VCRedist.2015+.x64", "Visual C++ Redistributable", "Microsoft", system, "Bibliotecas usadas por muitos jogos e programas.", "Libraries used by many games and programs."),
        ];
        var byId = apps.ToDictionary(app => app.Id);
        HubKit Kit(string pt, string en, string ptDescription, string enDescription, params string[] ids) =>
            new(Of(pt, en), Of(ptDescription, enDescription), ids.Select(id => byId[id]).ToArray());
        HubKit[] kits =
        [
            Kit("Essenciais", "Essentials", "Para um PC recém-formatado.", "For a freshly installed PC.", "Mozilla.Firefox", "7zip.7zip", "VideoLAN.VLC", "Microsoft.VCRedist.2015+.x64"),
            Kit("Desenvolvedor", "Developer", "Editor, versionamento e runtime.", "Editor, version control and runtime.", "Git.Git", "Microsoft.VisualStudioCode", "OpenJS.NodeJS.LTS", "Microsoft.WindowsTerminal"),
            Kit("Criador de conteúdo", "Creator", "Gravar, assistir e compactar.", "Record, watch and compress.", "OBSProject.OBSStudio", "VideoLAN.VLC", "7zip.7zip"),
        ];

        QueueItem[] queue = scenario == Scenario.Normal
        ?
        [
            new("OBS Studio", new(Of("Concluído", "Done"), Tone.Success), "") { },
            new("Visual Studio Code", new(Of("Baixando", "Downloading"), Tone.Info), Of("41,2 de 98,7 MiB", "41.2 of 98.7 MiB")) { IsActive = true, Percent = 42, CanCancel = true },
            new("Mozilla Firefox", new(Of("Instalando", "Installing"), Tone.Info), Of("O instalador não informa percentual.", "The installer reports no percentage.")) { IsActive = true },
            new("Brave", new(Of("Aguardando", "Waiting")), "") { CanCancel = true },
            new("Node.js LTS", new(Of("Falhou", "Failed"), Tone.Danger), Of("O instalador saiu com o código 1603. Nada foi alterado no restante da fila.", "The installer exited with code 1603. The rest of the queue was not affected.")) { CanRetry = true },
        ]
        : [];
        HubHistoryRow[] history = scenario == Scenario.Normal
        ?
        [
            new(Now.AddMinutes(-12), "OBS Studio", "32.0.2", new(Of("Concluído", "Done"), Tone.Success), "winget"),
            new(Now.AddDays(-1), "Node.js LTS", "24.11.0", new(Of("Falhou", "Failed"), Tone.Danger), Of("Código 1603", "Code 1603")),
            new(Now.AddDays(-3), "7-Zip", "25.01", new(Of("Concluído", "Done"), Tone.Success), "winget"),
            new(Now.AddDays(-9), "Git", "2.52.0", new(Of("Cancelado", "Cancelled"), Tone.Warning), Of("Cancelado por você", "Cancelled by you")),
        ]
        : [];

        var model = new AppHubViewModel(scenario == Scenario.Normal ? apps : [], scenario == Scenario.Normal ? kits : [], queue, history)
        {
            RestartRequired = scenario == Scenario.Normal,
            IsLoading = scenario == Scenario.Loading,
            Error = scenario == Scenario.Error
                ? Of("O WinGet não respondeu. Confira se o Instalador de Aplicativo está atualizado e tente de novo.",
                    "WinGet did not respond. Check that App Installer is up to date and try again.")
                : "",
        };
        foreach (var app in apps.Where(app => app.Id is "Mozilla.Firefox" or "VideoLAN.VLC" or "Microsoft.VisualStudioCode")) app.IsSelected = scenario == Scenario.Normal;
        return model;
    }

    // ── Inicializar ──

    public static StartupViewModelContract Startup(Scenario scenario = Scenario.Normal)
    {
        string enabled = Of("Ativado", "Enabled"), disabled = Of("Desativado", "Disabled"), unknown = Of("Desconhecido", "Unknown");
        string user = Of("Registro do usuário", "User registry"), machine = Of("Registro da máquina", "Machine registry"),
            folder = Of("Pasta Inicializar", "Startup folder"), task = Of("Tarefa agendada", "Scheduled task");
        var changeable = Of("Você pode desativar. A entrada fica guardada e pode ser reativada.", "You can turn this off. The entry is kept and can be turned back on.");
        StartupRowContract R(string name, string publisher, string source, bool? on, string path, bool canChange = true,
            string? details = null, bool inWindows = false, string? impact = null) =>
            new(name, publisher, source, on is null ? unknown : on.Value ? enabled : disabled, on == true, on == false)
            {
                Entry = new(canChange), FilePath = path, Details = details ?? changeable, CanManageInWindows = inWindows,
                Location = source, Impact = impact, Action = on == true ? Of("Desativar", "Turn off") : Of("Ativar", "Turn on"),
            };
        StartupRowContract[] rows =
        [
            R(Of("Bloco de Notas (exemplo)", "Notepad (sample)"), "Microsoft Corporation", user, true, Notepad),
            R(Of("Segurança do Windows (ícone)", "Windows Security (tray)"), "Microsoft Corporation", machine, true, Windows(@"System32\SecurityHealthSystray.exe"), false,
                Of("Protegida: faz parte da Segurança do Windows. Desligar esconderia alertas de proteção.", "Protected: part of Windows Security. Turning it off would hide protection alerts.")),
            R("Orchard Sync", "Orchard Labs", folder, false, @"C:\Sample\Orchard\sync.exe"),
            R("Atlas Updater", "Atlas Software", task, true, @"C:\Sample\Atlas\update.exe", false,
                Of("Protegida: tarefas agendadas são alteradas no Agendador de Tarefas do Windows.", "Protected: scheduled tasks are changed in Windows Task Scheduler."), true),
            R("Nimbus Tray", "Nimbus", user, true, @"C:\Sample\Nimbus\tray.exe", impact: Of("Alto", "High")),
            R(Of("Entrada sem assinatura", "Unsigned entry"), "—", machine, null, @"C:\Sample\unknown.exe", false,
                Of("Protegida: não foi possível confirmar o estado atual, então nada é alterado.", "Protected: the current state could not be confirmed, so nothing is changed.")),
        ];
        return new(scenario == Scenario.Normal ? rows : [])
        {
            IsBusy = scenario == Scenario.Loading,
            Warning = scenario == Scenario.Error
                ? Of("Não foi possível ler as tarefas agendadas. As demais origens foram lidas.", "Scheduled tasks could not be read. The other sources were read.")
                : "",
        };
    }

    // ── Privacidade ──

    public static PrivacyViewModel Privacy(Scenario scenario = Scenario.Normal)
    {
        var on = Of("Ativado", "On");
        var off = Of("Desativado", "Off");
        PrivacySetting S(string id, string ptName, string enName, string ptWhat, string enWhat, string ptThen, string enThen,
            bool sharing = true, bool admin = false) =>
            new(id, Of(ptName, enName), Of(ptWhat, enWhat), Of(ptThen, enThen), sharing ? new(on, Tone.Warning) : new(off, Tone.Success))
            {
                RequiresAdmin = admin, CanChange = sharing, ChangeLabel = Of("Desativar", "Turn off"),
                CanUndo = !sharing,
            };
        PrivacyGroup[] tracking =
        [
            new(Of("Personalização e anúncios", "Personalisation and ads"),
            [
                S("adid", "ID de publicidade", "Advertising ID", "Aplicativos usam um identificador para mostrar anúncios relacionados a você.",
                    "Apps use an identifier to show ads related to you.", "Ao desativar, os anúncios continuam, só deixam de ser personalizados.",
                    "Turning it off does not remove ads; they are just no longer personalised."),
                S("tips", "Dicas e sugestões na tela de bloqueio", "Tips on the lock screen", "O Windows mostra curiosidades e sugestões de produtos.",
                    "Windows shows fun facts and product suggestions.", "A tela de bloqueio passa a mostrar apenas a imagem.", "The lock screen shows only the picture.", false),
            ]),
            new(Of("Diagnóstico", "Diagnostics"),
            [
                S("diag", "Dados de diagnóstico opcionais", "Optional diagnostic data", "Envia à Microsoft informações extras sobre uso e falhas.",
                    "Sends Microsoft extra information about usage and crashes.", "Ficam só os dados obrigatórios. Alguns programas de pré-lançamento deixam de funcionar.",
                    "Only required data remains. Some preview programmes stop working.", true, true),
                new("policy", Of("Experiências personalizadas", "Tailored experiences"),
                    Of("Usa dados de diagnóstico para sugerir produtos.", "Uses diagnostic data to suggest products."),
                    Of("Sugestões deixam de usar seu histórico de diagnóstico.", "Suggestions stop using your diagnostic history."),
                    new(Of("Definido pela organização", "Set by your organisation"), Tone.Locked))
                {
                    CanChange = false,
                    UnavailableReason = Of("Uma política da organização controla este item. O WinCore não a sobrescreve.", "An organisation policy controls this item. WinCore does not override it."),
                },
            ]),
        ];
        PrivacyGroup[] permissions =
        [
            new(Of("Dispositivos", "Devices"),
            [
                S("cam", "Câmera para aplicativos", "Camera access for apps", "Aplicativos autorizados podem usar a câmera.", "Allowed apps can use the camera.",
                    "Chamadas de vídeo deixam de funcionar até você reativar.", "Video calls stop working until you turn it back on."),
                S("mic", "Microfone para aplicativos", "Microphone access for apps", "Aplicativos autorizados podem ouvir o microfone.", "Allowed apps can use the microphone.",
                    "Chamadas e gravações ficam sem áudio de entrada.", "Calls and recordings get no input audio."),
                S("loc", "Localização", "Location", "O Windows e aplicativos podem saber onde o computador está.", "Windows and apps can know where the PC is.",
                    "Clima, mapas e o fuso automático deixam de se ajustar.", "Weather, maps and automatic time zone stop adjusting.", false, true),
            ]),
        ];
        SecurityItem Item(string pt, string en, string ptWhat, string enWhat, Status state, string ptGuide, string enGuide, string uri) =>
            new(Of(pt, en), Of(ptWhat, enWhat), state, Of(ptGuide, enGuide), Of("Abrir no Windows", "Open in Windows"), new(uri));
        SecurityItem[] security =
        [
            Item("Antivírus (Microsoft Defender)", "Antivirus (Microsoft Defender)", "Proteção em tempo real contra malware.", "Real-time malware protection.",
                new(on, Tone.Success), "Mantenha ligado. Outro antivírus aparece aqui quando registrado.", "Keep it on. Another antivirus shows here when registered.", "windowsdefender://threat"),
            Item("SmartScreen", "SmartScreen", "Avisa sobre arquivos e sites de má reputação.", "Warns about files and sites with bad reputation.",
                new(on, Tone.Success), "As opções ficam em Controle de aplicativos e navegador.", "Options live in App & browser control.", "windowsdefender://appbrowser"),
            Item("Integridade de memória", "Memory integrity", "Bloqueia drivers maliciosos no núcleo do Windows.", "Blocks malicious drivers from the Windows core.",
                new(off, Tone.Warning), "Ligue em Segurança do dispositivo. Drivers antigos podem impedir.", "Turn it on in Device security. Old drivers may block it.", "windowsdefender://devicesecurity"),
            Item("Firewall", "Firewall", "Filtra conexões que chegam ao computador.", "Filters incoming connections.",
                new(on, Tone.Success), "Perfis de domínio, privado e público.", "Domain, private and public profiles.", "windowsdefender://network"),
            Item("Criptografia do dispositivo", "Device encryption", "Protege os arquivos se o computador for levado.", "Protects files if the PC is taken.",
                new(Of("Não confirmado", "Not confirmed"), Tone.Neutral), "A leitura exige administrador; confira nas Configurações.", "Reading it needs administrator; check in Settings.", "ms-settings:deviceencryption"),
        ];
        PrivacyFinding[] findings =
        [
            new(Of("Integridade de memória desativada", "Memory integrity is off"), Of("É uma proteção do núcleo do Windows. Só a Segurança do Windows a liga.", "It protects the Windows core. Only Windows Security turns it on."),
                new(Of("Atenção", "Attention"), Tone.Warning), 3, Of("Ver segurança", "View security")),
            new(Of("Dados de diagnóstico opcionais ativados", "Optional diagnostic data is on"), Of("Pode ser desativado e desfeito. Pede administrador.", "Can be turned off and undone. Needs administrator."),
                new(Of("Privacidade", "Privacy"), Tone.Info), 1, Of("Revisar", "Review")),
            new(Of("Câmera e microfone liberados para aplicativos", "Camera and microphone are open to apps"), Of("Normal se você usa chamadas de vídeo.", "Normal if you make video calls."),
                new(Of("Informativo", "For information"), Tone.Neutral), 2, Of("Ver permissões", "View permissions")),
        ];
        PrivacyChange[] history =
        [
            new(Now.AddHours(-2), Of("Dicas e sugestões na tela de bloqueio", "Tips on the lock screen"), on, off, new(Of("Aplicado", "Applied"), Tone.Success), true),
            new(Now.AddDays(-2), Of("Localização", "Location"), on, off, new(Of("Aplicado", "Applied"), Tone.Success), true),
            new(Now.AddDays(-6), Of("ID de publicidade", "Advertising ID"), off, on, new(Of("Desfeito", "Undone"), Tone.Neutral), false),
        ];
        var normal = scenario == Scenario.Normal;
        return new(normal ? findings : [], normal ? tracking : [], normal ? permissions : [], normal ? security : [], normal ? history : [])
        {
            IsLoading = scenario == Scenario.Loading,
            Error = scenario == Scenario.Error
                ? Of("Não foi possível ler as configurações de privacidade. Nada foi alterado.", "Privacy settings could not be read. Nothing was changed.") : "",
        };
    }

    // ── Aplicativos do Windows ──

    public static IReadOnlyList<WindowsAppRow> WindowsApps(Scenario scenario = Scenario.Normal)
    {
        var low = new Status(Of("Baixo impacto", "Low impact"), Tone.Info);
        var review = new Status(Of("Revisar antes", "Review first"), Tone.Warning);
        var core = new Status(Of("Parte do Windows", "Part of Windows"), Tone.Neutral);
        var removable = new Status(Of("Pode remover", "Removable"), Tone.Success);
        var locked = new Status(Of("Protegido", "Protected"), Tone.Locked);
        WindowsAppRow W(string name, string version, string ptImpact, string enImpact, Status classification, bool eligible,
            bool suggested, string ptDeps, string enDeps, string reasonPt = "", string reasonEn = "", string? icon = null,
            bool store = false, bool installed = true, Status? protection = null) => new()
        {
            Name = name, Summary = $"{version} · {Of("Pacote da Microsoft Store", "Microsoft Store package")} · Microsoft",
            Impact = Of(ptImpact, enImpact), Classification = classification, Eligible = eligible, Suggested = suggested,
            Protection = protection ?? (eligible ? removable : locked), Dependencies = Of(ptDeps, enDeps), IconPath = icon,
            ProtectionReason = Of(reasonPt, reasonEn), Installed = installed,
            Identity = $"Sample.{name.Replace(" ", "")}_{version}_x64__sample",
            Method = Of("Remoção do pacote para o seu usuário, com confirmação.", "Removes the package for your user, with confirmation."),
            StoreLinkVisibility = store ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed,
        };
        if (scenario != Scenario.Normal) return [];
        const string none = "Nenhuma dependência conhecida.", noneEn = "No known dependencies.";
        return
        [
            W("Microsoft News", "4.55.6", "Remove o app de notícias.", "Removes the news app.", low, true, true, none, noneEn),
            W("MSN Weather", "4.54.1", "Remove o app de clima.", "Removes the weather app.", low, true, true, none, noneEn),
            W("Clipchamp", "4.1.0", "Remove o editor de vídeo. Projetos locais podem ser perdidos.", "Removes the video editor. Local projects may be lost.", review, true, true,
                "Projetos salvos no app dependem dele para abrir.", "Projects saved in the app need it to open.", store: true),
            W("Microsoft Solitaire Collection", "4.22.3", "Remove o jogo e o progresso local.", "Removes the game and local progress.", low, false, true, none, noneEn,
                "Não instalado para este usuário.", "Not installed for this user.", installed: false,
                protection: new(Of("Não instalado", "Not installed"))),
            W(Of("Bloco de Notas", "Notepad"), "11.2510", "Editor padrão de arquivos de texto.", "Default editor for text files.", core, false, false,
                "Associações de arquivos .txt, .log e .ini.", "File associations for .txt, .log and .ini.",
                "Protegido: fora da lista aprovada de remoção. É o editor padrão do Windows.", "Protected: not on the approved removal list. It is the default Windows editor.", Notepad),
            W(Of("Segurança do Windows", "Windows Security"), "1000.29", "Central de proteção do sistema.", "System protection centre.", core, false, false,
                "Defender, firewall e alertas de proteção.", "Defender, firewall and protection alerts.",
                "Protegido: componente de segurança. Nunca é removido pelo WinCore.", "Protected: security component. WinCore never removes it.", Windows(@"System32\SecurityHealthSystray.exe")),
            W(Of("Vincular ao Celular", "Phone Link"), "1.25102", "Remove mensagens e notificações do telefone no PC.", "Removes phone messages and notifications on the PC.", review, true, false,
                "Integração do telefone nas Configurações.", "Phone integration in Settings.", store: true),
        ];
    }

    // ── Drivers ──

    public static DriversViewModel Drivers(Scenario scenario = Scenario.Normal)
    {
        var signed = new Status(Of("Assinado · Microsoft", "Signed · Microsoft"), Tone.Success);
        var ok = new Status(Of("Funcionando", "Working"), Tone.Success);
        string audio = Of("Som, vídeo e jogos", "Sound, video and games"), net = Of("Rede", "Network"), sys = Of("Sistema", "System"),
            video = Of("Vídeo", "Display");
        DriverDevice[] devices =
        [
            new("Sample HD Audio", "Contoso Audio", audio, "6.0.9733.1", "2025-10-07", signed, ok),
            new("Sample Ethernet 2.5 GbE", "Fabrikam", net, "1.1.4.43", "2025-03-12", signed, ok),
            new("Sample Bluetooth Adapter", "Fabrikam", "Bluetooth", "1.10.1061", "2024-09-18", signed, new(Of("Com problema (código 10)", "Problem (code 10)"), Tone.Danger)),
            new("Sample Management Engine", "Northwind", sys, "2406.5.5.0", "2025-08-02", signed, ok),
            new("Sample Graphics 12 GB", "Litware", video, "32.0.15.7652", "2026-01-20", signed, ok),
            new("Sample Legacy Device", "—", sys, "1.0.0.0", "2018-04-11", new(Of("Sem assinatura", "Unsigned"), Tone.Warning), new(Of("Desconectado", "Disconnected"))),
        ];
        DriverUpdate U(string device, string maker, string cls, string from, string to, long? size, bool restart, bool selected,
            Status? stage = null, bool active = false, double? percent = null, string error = "")
        {
            var update = new DriverUpdate
            {
                Device = device, Manufacturer = maker, Class = cls, InstalledVersion = from, AvailableVersion = to, Signature = signed,
                SizeBytes = size, RequiresRestart = restart, Stage = stage ?? new(""), IsActive = active, Percent = percent, Error = error,
                CanSelect = !active,
            };
            update.IsSelected = selected;
            return update;
        }
        DriverUpdate[] updates =
        [
            U("Sample HD Audio", "Contoso Audio", audio, "6.0.9733.1", "6.0.9786.1", 65_430_000, true, true),
            U("Sample Bluetooth Adapter", "Fabrikam", "Bluetooth", "1.10.1061", "1.10.1081", 4_300_000, false, true),
            U("Sample Management Engine", "Northwind", sys, "2406.5.5.0", "2441.6.1.0", 2_900_000, true, false,
                new(Of("Falhou", "Failed"), Tone.Danger), error: Of("O Windows Update devolveu 0x80240022. Tente de novo ou use as Configurações.", "Windows Update returned 0x80240022. Try again or use Settings.")),
            U("Sample Ethernet 2.5 GbE", "Fabrikam", net, "1.1.4.43", "1.1.5.2", null, false, false),
        ];
        DriverBackup[] backups =
        [
            new(Now.AddDays(-1), Of("18 pacotes de driver", "18 driver packages"), Of("412,6 MiB", "412.6 MiB"), @"D:\Sample\DriverBackup\2026-11-26"),
            new(Now.AddDays(-21), Of("17 pacotes de driver", "17 driver packages"), Of("398,1 MiB", "398.1 MiB"), @"D:\Sample\DriverBackup\2026-11-06"),
        ];
        DriverHistoryRow[] history =
        [
            new(Now.AddDays(-1), "Sample Graphics 12 GB", "32.0.15.7270 → 32.0.15.7652", new(Of("Instalado", "Installed"), Tone.Success), Of("Reiniciado", "Restarted")),
            new(Now.AddDays(-8), "Sample Management Engine", "2406.5.5.0 → 2441.6.1.0", new(Of("Falhou", "Failed"), Tone.Danger), "0x80240022"),
            new(Now.AddDays(-30), "Sample HD Audio", "6.0.9600.1 → 6.0.9733.1", new(Of("Aguardando reinício", "Restart pending"), Tone.Warning), ""),
        ];
        var normal = scenario == Scenario.Normal;
        return new(normal ? devices : [], normal ? updates : [], normal ? backups : [], normal ? history : [])
        {
            LastSearchText = scenario == Scenario.Normal || scenario == Scenario.Empty ? Now.AddMinutes(-6).ToString("g", Culture) : "—",
            RestartRequired = normal,
            IsSearching = scenario == Scenario.Loading,
            Error = scenario == Scenario.Error
                ? Of("Não foi possível consultar o Windows Update (0x8024402C). Confira a conexão e tente de novo.", "Windows Update could not be reached (0x8024402C). Check the connection and try again.")
                : "",
        };
    }
}
