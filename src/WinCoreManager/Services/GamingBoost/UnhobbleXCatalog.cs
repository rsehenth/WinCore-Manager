using System.IO;

namespace WinCoreManager.Services.GamingBoost;

/// <summary>The audited UnhobbleX release that ships with WinCore Manager. See docs/GAMING-BOOST.md.</summary>
internal static class UnhobbleXComponent
{
    internal const string Version = "0.0.1";
    internal const string Commit = "a94d24443fe70670b5e4f76e961624e5a92862e6";
    internal const string LoaderSha256 = "96002CAD648F0DC7FF82BA2F22104D1DF9C4EAC2BEC7F1321F79190DA6653A14";
    internal static Uri Project { get; } = new("https://github.com/villevu/UnhobbleX");
    internal static string DefaultLoaderPath => Path.Combine(AppContext.BaseDirectory, "Components", "UnhobbleX", "PhysXLoader.dll");
}

/// <summary>A PhysXCore.dll build the audited loader knows, told apart exactly as upstream does: size and CRC-32.</summary>
internal sealed record PhysXCoreBuild(string Version, long Size, uint Crc32, bool Cloth);

/// <summary>
/// The PhysX System Software installer some games bring along. The core inside it is the one the game shipped with.
/// Sha256 is null where the original could not be obtained for this audit; such a file must carry NVIDIA's or AGEIA's valid signature.
/// </summary>
internal sealed record BundledPhysX(string RelativePath, long Size, long MsiOffset, long MsiLength, PhysXCoreBuild Core, string? Sha256);

internal sealed record GameDefinition(
    string Id, string Name, int SteamAppId, string SteamFolder, string BinaryFolder, string Executable, string RuntimeVersion,
    IReadOnlyList<PhysXCoreBuild> Cores, string EffectsSetting)
{
    /// <summary>The game loads its own PhysXCore.dll; the installed NVIDIA runtime is never used.</summary>
    internal bool LocalCoreOnly { get; init; }
    /// <summary>The original installation may have no local PhysXLoader.dll and use the installed one.</summary>
    internal bool SystemLoader { get; init; }
    internal BundledPhysX? Bundled { get; init; }
    internal string? RequiredFile { get; init; }
    /// <summary>Upstream measured 12 threads as the best default for these games.</summary>
    internal bool TwelveThreads { get; init; }
    internal bool Experimental { get; init; }
    /// <summary>Extra empty switch file the loader requires before it hooks this game in Exact mode.</summary>
    internal string? OptInFile { get; init; }
    /// <summary>Localization key of a limitation documented by upstream.</summary>
    internal string? NoteKey { get; init; }
    internal Func<string, bool>? IsThisEdition { get; init; }
}

/// <summary>A store edition with a similar name whose engine does not use legacy CPU PhysX.</summary>
internal sealed record IncompatibleEdition(string Name, int SteamAppId);

/// <summary>Games supported by the audited UnhobbleX version, transcribed from tools/UnhobbleX/Games.cs at the pinned commit.</summary>
internal static class UnhobbleXCatalog
{
    private const string ApexSetting = "Options → Display → APEX PhysX: Medium / High";

    private static readonly PhysXCoreBuild Core283V37 = new("2.8.3.37", 3032416, 0xB25965F1, true);
    private static readonly PhysXCoreBuild Core283V31 = new("2.8.3.31", 3650912, 0x2A41ECCE, false);
    // Upstream checks only the size of this build; the CRC-32 was measured on NVIDIA's signed file (PhysX 9.23.1019).
    private static readonly PhysXCoreBuild Core283Current = new("2.8.3", 4788776, 0x16A6406B, false);
    private static readonly PhysXCoreBuild Core281V33 = new("2.8.1.33", 4543768, 0xAB09441A, true);
    private static readonly PhysXCoreBuild Core273V28 = new("2.7.3.28", 4146456, 0x528B2226, false);

    private static readonly BundledPhysX MafiaBundle = new(@"..\3rd\PhysX_9.10.0513_SystemSoftware.msi", 26978304, 0, 26978304,
        Core283V37, "40EDA77148C11C650E6301146052BF5F0B3EE4B811C4350D64F0E1098CDFFBB4");

    internal static IReadOnlyList<GameDefinition> Games { get; } =
    [
        new("borderlands2", "Borderlands 2", 49520, "Borderlands 2", @"Binaries\Win32", "Borderlands2.exe", "2.8.4",
            [new("2.8.4", 4318208, 0x986310DD, false)], "Video → PhysX Effects: Medium / High") { LocalCoreOnly = true },
        new("metro2033", "Metro 2033", 43110, "Metro 2033", "", "metro2033.exe", "2.8.3",
            [Core283V37, Core283V31, Core283Current], "Options → Advanced PhysX")
        {
            SystemLoader = true, TwelveThreads = true,
            Bundled = new(@"install\PhysX_10.02.22_9.10.0222_SystemSoftware.exe", 34304352, 6152915, 27258376, Core283V31, null),
        },
        new("metrolastlight", "Metro: Last Light", 43160, "Metro Last Light", "", "MetroLL.exe", "2.8.3",
            [new("2.8.3.43", 3421504, 0x31808860, true)], "Options → Advanced PhysX")
        { LocalCoreOnly = true, TwelveThreads = true, RequiredFile = "cudart32_41_22.dll" },
        new("mafia2", "Mafia II (Classic)", 50130, "Mafia II", "pc", "mafia2.exe", "2.8.3",
            [Core283V37, Core283V31, Core283Current], ApexSetting) { Bundled = MafiaBundle, IsThisEdition = exe => !IsMafiaDemo(exe) },
        new("mafia2demo", "Mafia II Public Demo", 50280, "Mafia II - Public Demo", "pc", "mafia2.exe", "2.8.3",
            [Core283V37, Core283V31, Core283Current], ApexSetting) { Bundled = MafiaBundle, IsThisEdition = IsMafiaDemo },
        new("arkhamasylum", "Batman: Arkham Asylum GOTY", 35140, "Batman Arkham Asylum GOTY", "Binaries", "ShippingPC-BmGame.exe", "2.8.1",
            [new("2.8.1.51", 4113760, 0xE7E0E2FA, true), Core281V33, new("2.8.1.58", 5827112, 0xC20196E2, false)],
            "Options → Graphics → PhysX: Normal / High")
        {
            SystemLoader = true, NoteKey = "GamingBoost.Note.ArkhamAsylum",
            Bundled = new(@"..\redist\PhysX_9.08.14_9.09.0814_SystemSoftware.exe", 41212184, 6153046, 34131976, Core281V33,
                "4A1364E2B1C6885BAC14F5147CD00F2CA6925389D3D8CE012E4E552F2ED68469"),
        },
        new("arkhamcity", "Batman: Arkham City GOTY", 200260, "Batman Arkham City GOTY", @"Binaries\Win32", "BatmanAC.exe", "2.8.4",
            [new("2.8.4.6", 3569000, 0x0048B81F, true)], "Launcher → Graphics → Hardware Accelerated PhysX: Normal / High") { LocalCoreOnly = true },
        new("mirrorsedge", "Mirror's Edge", 17410, "mirrors edge", "Binaries", "MirrorsEdge.exe", "2.8.0",
            [new("2.8.0.7", 2976848, 0xBC1603A1, false), new("2.8.0", 3933536, 0x0BCF242A, false)], "Options → PhysX")
        { Experimental = true, OptInFile = "par_allow280.txt", NoteKey = "GamingBoost.Note.Experimental" },
        new("cryostasis", "Cryostasis Tech Demo", 0, "", "", "cryostasis.exe", "2.7.3",
            [new("2.7.3.50", 3724640, 0xB46092B4, false), Core273V28, new("2.7.3.57", 5315112, 0x5C746EF9, false)], "")
        {
            SystemLoader = true, TwelveThreads = true,
            Bundled = new(@"PhysX\PhysX_8.11.18_SystemSoftware.exe", 35996952, 1543052, 34058760, Core273V28, null),
        },
    ];

    internal static IReadOnlyList<IncompatibleEdition> IncompatibleEditions { get; } =
    [
        new("Metro 2033 Redux", 286690),
        new("Metro: Last Light Redux", 287390),
        new("Mafia II: Definitive Edition", 1030830),
    ];

    internal static int DefaultThreads(GameDefinition game, int logical, int physical) =>
        Math.Max(2, Math.Min(game.TwelveThreads || logical == 16 && physical == 8 ? 12 : 8, logical));

    // The retail game and its public demo share the executable name and folder layout.
    private static bool IsMafiaDemo(string executable) =>
        new FileInfo(executable).Length == 24942232 && GameFiles.Crc32(executable) == 0x9CFF890B;
}
