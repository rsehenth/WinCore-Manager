using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinCoreManager.Localization;

namespace WinCoreManager.Models;

public enum AppCategory { All, System, Drivers, Hardware, Media, Productivity, Development, Ide, Browser, Communication, Design, Games, Utilities, Security }
public enum AppOrigin { Microsoft, Vendor, GitHub }
public enum AppNote { Optional, Compatibility, ThirdParty, Unsupported, Experimental }

public sealed record EssentialApp(string Id, string ProductName, AppCategory Category, Uri Page, AppOrigin Origin, AppNote Note, string? NameKey = null, string? Publisher = null, bool BrowserOnly = false,
    bool UnsignedInstaller = false)
{
    public string Name => NameKey is null ? ProductName : LocalizationService.Current[NameKey];
    public string Description => LocalizationService.Current[$"Essentials.App.{Id}"];
    public string CategoryLabel => LocalizationService.Current[$"Essentials.Category.{Category}"];
    public string OriginLabel => LocalizationService.Current[$"Essentials.Origin.{Origin}"];
    public string NoteLabel => LocalizationService.Current[$"Essentials.Note.{Note}"];
    public string OpenLabel => LocalizationService.Current.Format("Essentials.OpenNamed", Name);
    public ImageSource? Art => BundledArt(Id);
    internal static BitmapSource? BundledArt(string id)
    {
        try
        {
            var bitmap = System.Windows.Application.Current?.TryFindResource("Art.app." + id) as BitmapSource;
            return bitmap is { PixelWidth: > 0, PixelHeight: > 0 } ? bitmap : null;
        }
        catch (Exception error) when (error is IOException or FormatException or NotSupportedException
            or System.Windows.Markup.XamlParseException)
        {
            Services.DiagnosticTrace.Operation("app-center.bundled-art", error, "using icon fallback");
            return null;
        }
    }
    public string Glyph => Category switch
    {
        AppCategory.Drivers => "\uE950",
        AppCategory.Hardware => "\uE9D9",
        AppCategory.Media => "\uE714",
        AppCategory.Productivity => "\uE8A5",
        AppCategory.Development => "\uE943",
        AppCategory.Ide => "\uE756",
        _ => "\uE7B8"
    };
}

internal static class EssentialAppCatalog
{
    public static IReadOnlyList<EssentialApp> Apps { get; } = Array.AsReadOnly<EssentialApp>(
    [
        new("vc-aio", "Visual C++ Redistributable All-in-One", AppCategory.System, new("https://www.techpowerup.com/download/visual-c-redistributable-runtime-package-all-in-one/"), AppOrigin.Vendor, AppNote.ThirdParty, Publisher: "TechPowerUp"),
        new("directx", "DirectX End-User Runtime Web Installer", AppCategory.System, new("https://www.microsoft.com/pt-br/download/details.aspx?id=35"), AppOrigin.Microsoft, AppNote.Compatibility, Publisher: "Microsoft Corporation"),
        new("framework35", ".NET Framework 3.5", AppCategory.System, new("https://learn.microsoft.com/pt-br/dotnet/framework/install/dotnet-35-windows-11"), AppOrigin.Microsoft, AppNote.Compatibility, Publisher: "Microsoft Corporation"),
        new("desktop8", ".NET Desktop Runtime 8", AppCategory.System, new("https://dotnet.microsoft.com/pt-br/download/dotnet/8.0"), AppOrigin.Microsoft, AppNote.Unsupported, Publisher: "Microsoft Corporation"),
        new("desktop10", ".NET Desktop Runtime 10", AppCategory.System, new("https://dotnet.microsoft.com/pt-br/download/dotnet/10.0"), AppOrigin.Microsoft, AppNote.Compatibility, Publisher: "Microsoft Corporation"),
        new("desktop11", ".NET Desktop Runtime 11", AppCategory.System, new("https://dotnet.microsoft.com/en-us/download/dotnet/11.0"), AppOrigin.Microsoft, AppNote.Compatibility, Publisher: "Microsoft Corporation"),
        new("nvidia", "Drivers NVIDIA", AppCategory.Drivers, new("https://www.nvidia.com/pt-br/drivers/"), AppOrigin.Vendor, AppNote.Optional, "Essentials.DriverName.Nvidia", Publisher: "NVIDIA"),
        new("amd", "Drivers AMD", AppCategory.Drivers, new("https://www.amd.com/pt/support/download/drivers.html"), AppOrigin.Vendor, AppNote.Optional, "Essentials.DriverName.Amd", Publisher: "AMD"),
        new("cpuz", "CPU-Z", AppCategory.Hardware, new("https://www.cpuid.com/softwares/cpu-z.html"), AppOrigin.Vendor, AppNote.Optional, Publisher: "CPUID"),
        new("klite", "K-Lite Codec Pack Mega", AppCategory.Media, new("https://www.codecguide.com/download_k-lite_codec_pack_mega.htm"), AppOrigin.Vendor, AppNote.Optional, Publisher: "KLCP"),
        new("java", "Java", AppCategory.System, new("https://www.java.com/pt-br/download/manual.jsp"), AppOrigin.Vendor, AppNote.Compatibility, Publisher: "Oracle Corporation"),
        new("winrar", "WinRAR", AppCategory.Productivity, new("https://www.win-rar.com/download.html"), AppOrigin.Vendor, AppNote.Optional, Publisher: "win.rar GmbH"),
        new("libreoffice", "LibreOffice", AppCategory.Productivity, new("https://www.libreoffice.org/download/download-libreoffice/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "The Document Foundation"),
        new("appflowy", "AppFlowy", AppCategory.Productivity, new("https://appflowy.com/download"), AppOrigin.Vendor, AppNote.Optional, Publisher: "AppFlowy"),
        new("affine", "AFFiNE", AppCategory.Productivity, new("https://github.com/toeverything/AFFiNE"), AppOrigin.GitHub, AppNote.Optional, Publisher: "TOEVERYTHING PTE. LTD."),
        new("stirling", "Stirling PDF", AppCategory.Productivity, new("https://github.com/Stirling-Tools/Stirling-PDF"), AppOrigin.GitHub, AppNote.Optional, Publisher: "Stirling Tools"),
        new("paperbat", "Paperbat", AppCategory.Productivity, new("https://github.com/TargetZero1/paperbat"), AppOrigin.GitHub, AppNote.Optional, Publisher: "TargetZero1", UnsignedInstaller: true),
        new("artcraft", "ArtCraft Launcher", AppCategory.Media, new("https://github.com/storytold/craft-launcher"), AppOrigin.GitHub, AppNote.Optional, Publisher: "Learning Machines LLC"),
        new("windirstat", "WinDirStat", AppCategory.Productivity, new("https://github.com/windirstat/windirstat"), AppOrigin.GitHub, AppNote.Optional, Publisher: "The WinDirStat Team"),
        new("markdown-core", "Markdown Core", AppCategory.Productivity, new("https://github.com/rsehenth/markdown-core"), AppOrigin.GitHub, AppNote.Optional, Publisher: "Lucas Sehnem", UnsignedInstaller: true),
        new("markdown-rust", "Markdown Rust (Preview)", AppCategory.Productivity, new("https://github.com/rsehenth/MarkdownRust"), AppOrigin.GitHub, AppNote.Optional, Publisher: "Lucas Sehnem", UnsignedInstaller: true),
        new("openbot", "OpenBot", AppCategory.Productivity, new("https://openbot.run/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Synthetify Labs"),
        new("recordly", "Recordly", AppCategory.Media, new("https://github.com/webadderallorg/Recordly"), AppOrigin.GitHub, AppNote.Optional, Publisher: "webadderall"),
        new("nextgenup", "NextGenUp", AppCategory.Media, new("https://github.com/riponcm/nextgenUp"), AppOrigin.GitHub, AppNote.Optional),
        new("tracedraw", "TraceDraw", AppCategory.Media, new("https://github.com/tracedraw/tracedraw"), AppOrigin.GitHub, AppNote.Experimental, Publisher: "TraceDraw"),
        new("arroxy", "Arroxy", AppCategory.Media, new("https://github.com/Arroxy/Arroxy"), AppOrigin.GitHub, AppNote.Optional, Publisher: "Antonio Orionus"),
        new("misterdownload", "Mister Download Manager", AppCategory.Media, new("https://github.com/anefzaoui/misterdownloadmanager"), AppOrigin.GitHub, AppNote.Optional, Publisher: "Ahmed Nefzaoui"),
        new("prism", "Prism Download Manager", AppCategory.Media, new("https://github.com/FortoGraphy/prism-download-manager"), AppOrigin.GitHub, AppNote.Optional, Publisher: "FortoGraphy", UnsignedInstaller: true),
        new("python", "Python", AppCategory.Development, new("https://www.python.org/downloads/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Python Software Foundation"),
        new("nodejs", "Node.js", AppCategory.Development, new("https://nodejs.org/en/download"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Node.js Foundation"),
        new("git", "Git", AppCategory.Development, new("https://git-scm.com/install/windows"), AppOrigin.Vendor, AppNote.Optional, Publisher: "The Git Development Community"),
        new("docker", "Docker Desktop", AppCategory.Development, new("https://www.docker.com/products/docker-desktop/"), AppOrigin.Vendor, AppNote.Compatibility, Publisher: "Docker Inc."),
        new("kiro", "Kiro", AppCategory.Ide, new("https://kiro.dev/downloads/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Amazon Web Services"),
        new("orca", "Orca", AppCategory.Ide, new("https://orca.dev/download"), AppOrigin.Vendor, AppNote.Optional),
        new("rscode", "RSCode", AppCategory.Ide, new("https://github.com/rokartur/rscode"), AppOrigin.GitHub, AppNote.Optional, Publisher: "Artur Rok"),
        new("opencode", "OpenCode", AppCategory.Ide, new("https://opencode.ai/product"), AppOrigin.Vendor, AppNote.Optional, Publisher: "OpenCode"),
        new("freebuff", "Freebuff", AppCategory.Ide, new("https://freebuff.com/"), AppOrigin.Vendor, AppNote.Optional),
        new("commandcode", "Command Code", AppCategory.Ide, new("https://commandcode.ai/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Command Code"),
        new("qoder", "Qoder", AppCategory.Ide, new("https://qoder.com/qoder"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Qoder"),
        new("vscode", "Visual Studio Code", AppCategory.Ide, new("https://code.visualstudio.com/download"), AppOrigin.Microsoft, AppNote.Optional, Publisher: "Microsoft Corporation"),
        new("chrome", "Google Chrome", AppCategory.Browser, new("https://www.google.com/chrome/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Google LLC"),
        new("firefox", "Mozilla Firefox", AppCategory.Browser, new("https://www.mozilla.org/firefox/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Mozilla"),
        new("brave", "Brave Browser", AppCategory.Browser, new("https://brave.com/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Brave Software"),
        new("edge", "Microsoft Edge", AppCategory.Browser, new("https://www.microsoft.com/edge"), AppOrigin.Vendor, AppNote.Compatibility, Publisher: "Microsoft Corporation"),
        new("vivaldi", "Vivaldi", AppCategory.Browser, new("https://vivaldi.com/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Vivaldi Technologies"),
        new("opera", "Opera", AppCategory.Browser, new("https://www.opera.com/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Opera"),
        new("opera-gx", "Opera GX", AppCategory.Browser, new("https://www.opera.com/gx"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Opera"),
        new("librewolf", "LibreWolf", AppCategory.Browser, new("https://librewolf.net/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "LibreWolf"),
        new("madify", "Madify", AppCategory.Browser, new("https://github.com/madriztra/Madify"), AppOrigin.GitHub, AppNote.Optional, Publisher: "Madriztra", UnsignedInstaller: true),
        new("folio", "Folio Browser", AppCategory.Browser, new("https://github.com/folio-browser/desktop"), AppOrigin.GitHub, AppNote.Experimental, Publisher: "Folio", UnsignedInstaller: true),
        new("zen", "Zen Browser", AppCategory.Browser, new("https://zen-browser.app/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Zen Browser"),
        new("tor-browser", "Tor Browser", AppCategory.Browser, new("https://www.torproject.org/download/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "The Tor Project"),
        new("discord", "Discord", AppCategory.Communication, new("https://discord.com/download"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Discord Inc."),
        new("telegram", "Telegram Desktop", AppCategory.Communication, new("https://desktop.telegram.org/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Telegram"),
        new("whatsapp", "WhatsApp", AppCategory.Communication, new("https://www.whatsapp.com/download"), AppOrigin.Vendor, AppNote.Optional, Publisher: "WhatsApp Inc."),
        new("zapfast", "ZapFast", AppCategory.Communication, new("https://github.com/crmne/zapfast"), AppOrigin.GitHub, AppNote.ThirdParty, Publisher: "Carmine Paolino"),
        new("signal", "Signal", AppCategory.Communication, new("https://signal.org/download/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Signal Messenger"),
        new("slack", "Slack", AppCategory.Communication, new("https://slack.com/downloads/windows"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Slack Technologies"),
        new("teams", "Microsoft Teams", AppCategory.Communication, new("https://www.microsoft.com/microsoft-teams/download-app"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Microsoft Corporation"),
        new("zoom", "Zoom", AppCategory.Communication, new("https://zoom.us/download"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Zoom Communications"),
        new("thunderbird", "Mozilla Thunderbird", AppCategory.Communication, new("https://www.thunderbird.net/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Mozilla Thunderbird"),
        new("viber", "Viber", AppCategory.Communication, new("https://www.viber.com/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Rakuten"),
        new("teamspeak", "TeamSpeak", AppCategory.Communication, new("https://www.teamspeak.com/en/downloads/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "TeamSpeak Systems"),
        new("obs", "OBS Studio", AppCategory.Media, new("https://obsproject.com/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "OBS Project"),
        new("mediahuman", "MediaHuman YouTube to MP3 Converter", AppCategory.Media, new("https://www.mediahuman.com/youtube-to-mp3/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "MediaHuman"),
        new("youtube-dl", "youtube-dl", AppCategory.Media, new("https://github.com/ytdl-org/youtube-dl"), AppOrigin.GitHub, AppNote.Optional, Publisher: "ytdl-org"),
        new("shadetube", "ShadeTube", AppCategory.Media, new("https://github.com/shadesofdeath/ShadeTube"), AppOrigin.GitHub, AppNote.Optional, Publisher: "shadesofdeath", UnsignedInstaller: true),
        new("image-viewer", "Image Viewer", AppCategory.Media, new("https://github.com/dragonofmercy/image-viewer"), AppOrigin.GitHub, AppNote.Optional, Publisher: "DragonOfMercy", UnsignedInstaller: true),
        new("kodi", "Kodi", AppCategory.Media, new("https://kodi.tv/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Team Kodi"),
        new("concat", "Concat", AppCategory.Media, new("https://concat.standalones.org/"), AppOrigin.GitHub, AppNote.Optional, Publisher: "jub0t"),
        new("inkscape", "Inkscape", AppCategory.Design, new("https://inkscape.org/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Inkscape Project"),
        new("penpot", "Penpot", AppCategory.Design, new("https://penpot.app/"), AppOrigin.GitHub, AppNote.Optional, Publisher: "Kaleidos", BrowserOnly: true),
        new("excalidraw", "Excalidraw", AppCategory.Design, new("https://excalidraw.com/"), AppOrigin.GitHub, AppNote.Optional, Publisher: "Excalidraw", BrowserOnly: true),
        new("steam", "Steam", AppCategory.Games, new("https://store.steampowered.com/about/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Valve"),
        new("battlenet", "Battle.net", AppCategory.Games, new("https://www.blizzard.com/apps/battle.net/desktop"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Blizzard Entertainment"),
        new("epic", "Epic Games Launcher", AppCategory.Games, new("https://store.epicgames.com/download"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Epic Games"),
        new("gog", "GOG GALAXY", AppCategory.Games, new("https://www.gog.com/galaxy"), AppOrigin.Vendor, AppNote.Optional, Publisher: "GOG"),
        new("ubisoft", "Ubisoft Connect", AppCategory.Games, new("https://ubisoftconnect.com/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Ubisoft"),
        new("ea", "EA app", AppCategory.Games, new("https://www.ea.com/ea-app"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Electronic Arts"),
        new("xbox", "Xbox", AppCategory.Games, new("https://www.xbox.com/apps/xbox-app-for-pc"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Microsoft Corporation"),
        new("mumuplayer", "MuMu Player", AppCategory.Games, new("https://www.mumuplayer.com/pt/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "NetEase"),
        new("uv", "uv", AppCategory.Development, new("https://docs.astral.sh/uv/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Astral Software Inc."),
        new("github-cli", "GitHub CLI", AppCategory.Development, new("https://cli.github.com/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "GitHub"),
        new("antigravity", "Google Antigravity", AppCategory.Development, new("https://antigravity.google/download"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Google"),
        new("skills-manager", "Skills Manager", AppCategory.Development, new("https://github.com/xingkongliang/skills-manager"), AppOrigin.GitHub, AppNote.Optional, Publisher: "xingkongliang", UnsignedInstaller: true),
        new("notepad-plus-plus", "Notepad++", AppCategory.Development, new("https://notepad-plus-plus.org/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Notepad++"),
        new("vscodium", "VSCodium", AppCategory.Development, new("https://vscodium.com/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "VSCodium"),
        new("postman", "Postman", AppCategory.Development, new("https://www.postman.com/downloads/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Postman"),
        new("virtualbox", "Oracle VM VirtualBox", AppCategory.Development, new("https://www.virtualbox.org/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Oracle"),
        new("rufus", "Rufus", AppCategory.Utilities, new("https://rufus.ie/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Pete Batard"),
        new("ventoy", "Ventoy", AppCategory.Utilities, new("https://www.ventoy.net/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Ventoy"),
        new("lightshot", "Lightshot", AppCategory.Utilities, new("https://app.prntscr.com/pt-br/index.html"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Skillbrains"),
        new("soulseek", "Soulseek", AppCategory.Utilities, new("https://www.slsknet.org/news/node/1"), AppOrigin.Vendor, AppNote.ThirdParty),
        new("7zip", "7-Zip", AppCategory.Utilities, new("https://www.7-zip.org/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Igor Pavlov"),
        new("peazip", "PeaZip", AppCategory.Utilities, new("https://peazip.github.io/"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Giorgio Tani"),
        new("rustyrar", "RustyRAR", AppCategory.Utilities, new("https://github.com/Sujalx77/Rustyrar"), AppOrigin.GitHub, AppNote.Optional, Publisher: "Sujalx7", UnsignedInstaller: true),
        new("rustyfiles", "RustyFiles", AppCategory.Utilities, new("https://github.com/gelenmedya/rustyfiles"), AppOrigin.GitHub, AppNote.Optional, Publisher: "Özer Güzel", UnsignedInstaller: true),
        new("framerust", "Frame Rust", AppCategory.Utilities, new("https://github.com/aliumutidiz/frame-rust"), AppOrigin.GitHub, AppNote.Optional, Publisher: "aliumutidiz"),
        new("argus", "Argus", AppCategory.Utilities, new("https://github.com/Ray-lea/Argus"), AppOrigin.GitHub, AppNote.Optional, Publisher: "Argus contributors"),
        new("arke", "Arke", AppCategory.Utilities, new("https://github.com/Koimsurai/Arke"), AppOrigin.GitHub, AppNote.Optional, Publisher: "Koimsurai", UnsignedInstaller: true),
        new("rustdesk", "RustDesk", AppCategory.Utilities, new("https://github.com/rustdesk/rustdesk"), AppOrigin.GitHub, AppNote.Optional, Publisher: "Purslane Tech Pte. Ltd."),
        new("adwcleaner", "Malwarebytes AdwCleaner", AppCategory.Security, new("https://www.malwarebytes.com/adwcleaner"), AppOrigin.Vendor, AppNote.Optional, Publisher: "Malwarebytes"),
        new("xna", "Microsoft XNA Framework Redistributable 4.0 Refresh", AppCategory.System, new("https://www.microsoft.com/download/details.aspx?id=20914"), AppOrigin.Vendor, AppNote.Compatibility, Publisher: "Microsoft Corporation"),
        new("webview2", "Microsoft Edge WebView2 Runtime", AppCategory.System, new("https://developer.microsoft.com/microsoft-edge/webview2/"), AppOrigin.Vendor, AppNote.Compatibility, Publisher: "Microsoft Corporation"),
        new("aspnet10", "Microsoft ASP.NET Core Runtime 10", AppCategory.System, new("https://dotnet.microsoft.com/download/dotnet/10.0"), AppOrigin.Vendor, AppNote.Compatibility, Publisher: "Microsoft Corporation"),
        new("windows11-mct", "Media Creation Tool (Windows 11)", AppCategory.System, new("https://www.microsoft.com/software-download/windows11"), AppOrigin.Microsoft, AppNote.Optional, NameKey: "Essentials.AppName.windows11-mct", Publisher: "Microsoft Corporation"),
        new("windows10-mct", "Media Creation Tool (Windows 10)", AppCategory.System, new("https://www.microsoft.com/software-download/windows10"), AppOrigin.Microsoft, AppNote.Unsupported, NameKey: "Essentials.AppName.windows10-mct", Publisher: "Microsoft Corporation"),
    ]);
}
