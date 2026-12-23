# Gera Themes/Tokens.{Dark,Light,HighContrast}.xaml a partir de uma tabela, para as três skins não divergirem.
# Uso (na raiz do repositório): python -I tools/New-ThemeTokens.py
import pathlib

THEMES = pathlib.Path(__file__).resolve().parent.parent / "src" / "WinCoreManager" / "Themes"


def sys_color(name):
    return "{DynamicResource {x:Static SystemColors.%sColorKey}}" % name


# (chave, dark, light, alto contraste); strings soltas viram comentários de seção.
SOLID = [
    "superfícies",
    ("SidebarBgBrush", "#091426", "#E3EBF7", "Window"),
    ("WindowBgBrush", "#070F1E", "#EEF3FA", "Window"),
    ("CardBgBrush", "#0C1B30", "#FFFFFF", "Window"),
    ("CardHoverBrush", "#122541", "#F6F9FD", "Control"),
    ("SubtleBgBrush", "#0F2138", "#F3F7FC", "Window"),
    ("InsetBgBrush", "#081324", "#E9F0FA", "Window"),
    ("PopupBgBrush", "#14263F", "#FFFFFF", "Window"),
    ("ButtonBgBrush", "#14263F", "#EEF3FB", "Control"),
    ("RowHoverBrush", "#132844", "#EAF2FD", "Control"),
    ("RowAltBrush", "#06FFFFFF", "#05000000", "Window"),
    ("HoverLayerBrush", "#1A28B9FF", "#120A66CC", "Control"),
    "contornos",
    ("BorderBrush", "#1F3A5C", "#D3DFEF", "WindowText"),
    ("BorderStrongBrush", "#2F5079", "#B3C4DD", "WindowText"),
    ("BorderControlBrush", "#5B7BA3", "#5F7392", "WindowText"),
    ("GridLineBrush", "#1A314F", "#E2E9F4", "WindowText"),
    ("ScrollThumbBrush", "#5B7BA3", "#6E819F", "WindowText"),
    ("ScrollThumbHoverBrush", "#7395BF", "#5F7392", "Highlight"),
    ("ScrollThumbDragBrush", "#8AAFDB", "#4B5E7C", "Highlight"),
    ("ToggleOffBrush", "#2A3C50", "#CBD6E6", "GrayText"),
    "texto",
    ("TextPrimaryBrush", "#F1F6FF", "#0F1F36", "WindowText"),
    ("TextSecondaryBrush", "#B2C2D8", "#44577A", "WindowText"),
    ("TextMutedBrush", "#93A6C2", "#4F6283", "WindowText"),
    ("TextDisabledBrush", "#5A6B85", "#8E9DB5", "GrayText"),
    "acento",
    ("AccentBrush", "#0A72E0", "#0A66CC", "Highlight"),
    ("AccentHoverBrush", "#1481F0", "#0857AE", "Highlight"),
    ("AccentPressedBrush", "#0860BF", "#064A93", "Highlight"),
    ("OnAccentBrush", "#FFFFFF", "#FFFFFF", "HighlightText"),
    ("AccentTextBrush", "#5CC4FF", "#0857AE", "WindowText"),
    ("AccentSubtleBrush", "#12375C", "#DDEBFD", "Window"),
    ("AccentSubtleHoverBrush", "#17436E", "#CFE1FB", "Window"),
    ("AccentBorderBrush", "#2A6FB0", "#9EC2EF", "Highlight"),
    ("RowSelectedBrush", "#113C69", "#DDEBFD", "Window"),
    "estados",
    ("SuccessBrush", "#54E78F", "#14703A", "WindowText"),
    ("SuccessSubtleBrush", "#0B352C", "#E2F4E9", "Window"),
    ("WarningBrush", "#FFC46A", "#8A5200", "WindowText"),
    ("WarningSubtleBrush", "#3B2C19", "#FCF0DC", "Window"),
    ("DiskUsedValueBrush", "#FF9B55", "#A34108", "WindowText"),
    ("DiskMapDarkOrangeBrush", "#703219", "#EAA172", "Window"),
    ("DiskMapOrangeBrush", "#8D401B", "#FFC586", "Window"),
    ("DiskMapAmberBrush", "#684C0F", "#FFE19A", "Window"),
    ("DiskMapGreenBrush", "#315221", "#CBE7A7", "Window"),
    ("DiskMapTealBrush", "#145651", "#AEE6DB", "Window"),
    ("DiskMapBlueBrush", "#234B78", "#B3D1FA", "Window"),
    ("DangerBrush", "#C63D4F", "#C0392B", "Highlight"),
    ("DangerTextBrush", "#FF8998", "#B3261E", "WindowText"),
    ("DangerBorderBrush", "#8C3F52", "#E5AAA6", "WindowText"),
    ("DangerSubtleBrush", "#3E2534", "#FBE9EC", "Window"),
    ("DangerHoverBrush", "#A93243", "#A22F23", "Highlight"),
    ("InfoSubtleBrush", "#10294A", "#E3EFFD", "Window"),
    "medidores: a temperatura colore só o texto da cápsula; o WinCore Score não usa cor térmica",
    ("ThermalColdTextBrush", "#4AA3FF", "#0A5CB8", "WindowText"),
    ("ThermalNormalTextBrush", "#3ED598", "#0F6B34", "WindowText"),
    ("ThermalWarmTextBrush", "#F2C14E", "#7A5200", "WindowText"),
    ("ThermalHotTextBrush", "#FF6B6B", "#A8231C", "WindowText"),
    ("ScoreGaugeBrush", "#28B9FF", "#0A66CC", "WindowText"),
    ("GaugeCpuBrush", "#28B9FF", "#0A66CC", "WindowText"),
    ("GaugeRamBrush", "#B79CFF", "#6D4FD0", "WindowText"),
    ("GaugeGpuBrush", "#54E78F", "#14703A", "WindowText"),
    ("GaugeDiskBrush", "#0A72E0", "#0A66CC", "Highlight"),
    ("PurpleBrush", "#B79CFF", "#5B3FC4", "WindowText"),
    ("CyanBrush", "#28B9FF", "#0A66CC", "WindowText"),
    ("WidgetCpuBrush", "#5CB2FF", "#1456B8", "WindowText"),
    ("WidgetGpuBrush", "#2DD4BF", "#0B7A70", "WindowText"),
    ("WidgetRamBrush", "#B79CFF", "#5B3FC4", "WindowText"),
    ("WidgetDiskBrush", "#FFC46A", "#8A5200", "WindowText"),
    ("GlowBorderBrush", "#2F8FE8", "#4C94E6", "Highlight"),
    "painéis de arte: azul-marinho nas duas skins para os recortes comporem sem moldura",
    ("OnHeroBrush", "#F1F6FF", "#F1F6FF", "WindowText"),
    ("OnHeroMutedBrush", "#B2C2D8", "#C5D4EA", "WindowText"),
    ("OnHeroAccentBrush", "#5CC4FF", "#7CCFFF", "WindowText"),
    ("OnPrimaryBrush", "#FFFFFF", "#FFFFFF", "HighlightText"),
    "placa do ícone selecionado na navegação e trilha de progresso",
    ("IconPlateBrush", "#EAF3FF", "#FFFFFF", "Window"),
    ("ProgressTrackBrush", "#22344B", "#E1E9F5", "GrayText"),
    "cartão de estimativa da Limpeza: claro na Light, azul-marinho na Dark",
    ("OnCleanupMutedBrush", "#B2C2D8", "#44577A", "WindowText"),
    ("OnCleanupAccentBrush", "#5CC4FF", "#0857AE", "WindowText"),
    ("CleanupBorderBrush", "#2F8FE8", "#C6DAF4", "Highlight"),
]

# (chave, paradas dark, paradas light, alto contraste, "inicio|fim")
GRADIENTS = [
    ("PageGradientBrush", "#0B1C36 0,#070F1E 0.3,#070F1E 1", "#F8FBFF 0,#EEF3FA 0.3,#EEF3FA 1", "Window", "0.6,0|0.4,1"),
    ("SidebarGradientBrush", "#0C1C34 0,#091426 0.6,#07101F 1", "#E9F0FA 0,#E3EBF7 0.6,#DCE6F5 1", "Window", "0,0|0,1"),
    ("CardGradientBrush", "#102441 0,#0B192E 1", "#FFFFFF 0,#FAFCFF 1", "Window", "0,0|1,1"),
    ("TableHeaderBrush", "#17304F 0,#142849 1", "#EBF2FC 0,#E3ECF9 1", "Window", "0,0|0,1"),
    ("PrimaryGradientBrush", "#0E74E2 0,#0A61CC 0.5,#084DAC 1", "#0D6DD9 0,#0A5DC4 0.5,#074AA3 1", "Highlight", "0,0|0,1"),
    ("NavSelectedBrush", "#0A74E6 0,#0B4A9E 0.55,#0A2F66 1", "#0A6BD6 0,#0857AE 1", "Highlight", "0,0|1,0.4"),
    ("HeroBrush", "#12315A 0,#0A1B33 0.55,#081428 1", "#14365F 0,#0D2443 0.55,#0A1B33 1", "Window", "0,0|1,1"),
    ("TileBlueBrush", "#11365F 0,#0C1F3A 1", "#E3EFFD 0,#F5F9FF 1", "Window", "0,0|1,1"),
    ("TilePurpleBrush", "#2A2058 0,#141635 1", "#ECE7FB 0,#F8F6FE 1", "Window", "0,0|1,1"),
    ("TileAmberBrush", "#3B2A18 0,#161B29 1", "#FCF0DC 0,#FEF9F0 1", "Window", "0,0|1,1"),
    ("TileCyanBrush", "#0E3A57 0,#0B1F39 1", "#DFF3FE 0,#F4FBFF 1", "Window", "0,0|1,1"),
    ("ProgressFillBrush", "#2F7DF6 0,#35D0FF 1", "#0A55C4 0,#007BB5 1", "Highlight", "0,0|1,0"),
    ("CleanupHeroBrush", "#12315A 0,#0A1B33 0.55,#081428 1", "#FFFFFF 0,#F2F8FF 0.55,#E5F0FF 1", "Window", "0,0|1,1"),
]

# (tipo, chave, dark, light, alto contraste)
RAW = [
    ("Color", "AccentColor", "#28B9FF", "#0A66CC", "#FFFFFFFF"),
    ("Color", "AccentColorClear", "#0028B9FF", "#000A66CC", "#00000000"),
    ("Color", "ShadowColor", "#000000", "#0F1F36", "#00000000"),
    ("sys:Double", "PopupShadowOpacity", "0.5", "0.16", "0"),
    ("sys:Double", "ArtOpacity", "1", "0.3", "0"),
    ("Color", "ProgressGlowColor", "#8BE4FF", "#00A6E0", "#FFFFFFFF"),
    ("sys:Double", "SidebarArtOpacity", "1", "0", "0"),
    ("sys:Double", "BannerOpacity", "0.85", "0.95", "0"),
    ("sys:Boolean", "RichVisuals", "True", "True", "False"),
    ("Visibility", "DecorativeArtVisibility", "Visible", "Visible", "Collapsed"),
]

# Medidor 3D por skin: (arte pré-renderizada, paradas do mostrador); no alto contraste o medidor é plano.
VISUAL = "pack://application:,,,/WinCoreManager;component/Assets/Visual/"
GAUGE = {
    "Dark": ("dark", ["#132A4B 0", "#0B1A31 0.78", "#06101F 1"]),
    "Light": ("light", ["#FFFFFF 0", "#F1F6FD 0.78", "#DCE6F4 1"]),
}

MODULE_ART = [
    ("ModuleArt.cleanup.body", "cleanup-eraser-body"),
    ("ModuleArt.cleanup.sleeve", "cleanup-eraser-sleeve"),
    ("ModuleArt.cleanup.sparkles", "cleanup-sparkles"),
    ("ModuleArt.uninstaller.bin", "uninstaller-bin"),
    ("ModuleArt.uninstaller.lid", "uninstaller-lid"),
    ("ModuleArt.maintenance.wrench", "maintenance-wrench"),
    ("ModuleArt.network.router", "network-router"),
    ("ModuleArt.network.waves", "network-waves"),
    ("ModuleArt.apps.window", "apps-window"),
    ("ModuleArt.apps.tiles", "apps-tiles"),
    ("ModuleArt.benchmark.gauge", "benchmark-gauge"),
    ("ModuleArt.benchmark.needle", "benchmark-needle"),
    ("ModuleArt.disk.body", "disk-body"),
    ("ModuleArt.disk.platter", "disk-platter"),
    ("ModuleArt.disk.led", "disk-led"),
    ("NetworkArt.scan", "net-scan"),
    ("NetworkArt.dns", "net-dns"),
    ("NetworkArt.diagnostics", "net-diag"),
]

# Barra de resultado do Benchmark por skin: trilho (vertical), preenchimento, preenchimento neutro e brilho da ponta (horizontais).
SCORE_BAR = {
    "Dark": ("dark", ["#040B1E 0,#0A1A38 1", "#0B3C9A 0,#1273C8 0.55,#22C3EC 1", "#3B4C69 0,#8CA0BE 1", "#0066E4FF 0,#3066E4FF 0.55,#C8E6FBFF 1"]),
    "Light": ("light", ["#CCDAEE 0,#E8EFF9 1", "#0A4FB8 0,#0A72D6 0.55,#12A5DA 1", "#596C8E 0,#93A5C2 1", "#00CFF4FF 0,#30CFF4FF 0.55,#C0E4F9FF 1"]),
}
# Skins chapadas e Alto Contraste: trilho, preenchimento, neutro, contorno, sinal de "acima da escala".
SCORE_BAR_FLAT = {
    "FullBlack": ("#2B2B2B", "#1AEBFF", "#B0B0B0", "Transparent", "#000000"),
    "FullWhite": ("#EAEAEA", "#0A66CC", "#5C5C5C", "Transparent", "#FFFFFF"),
    "HighContrast": tuple(sys_color(n) for n in ("Window", "Highlight", "GrayText", "WindowText", "HighlightText")),
}

# Arte do cartão da Limpeza por skin: (chave, dark, light); no alto contraste não há arte.
# Botão primário 3D: (reflexo superior, chanfro, base, aro no hover, sombra ao pressionar). Plano nas demais skins.
PRIMARY_BUTTON = {
    "Dark": ("#2CFFFFFF 0,#10FFFFFF 0.45,#00FFFFFF 0.55", "#5CCFF0FF 0,#0CFFFFFF 0.35,#00000A20 0.65,#48000A20 1",
             "#80020A1C", "#A066D4FF", "#30000A20"),
    "Light": ("#30FFFFFF 0,#12FFFFFF 0.45,#00FFFFFF 0.55", "#66FFFFFF 0,#0CFFFFFF 0.35,#00001A40 0.65,#40001A40 1",
              "#42063A80", "#C07CCBFF", "#2E001A40"),
}
NEBULA = "pack://application:,,,/WinCoreManager;component/Assets/Nebula/"
ART = [
    ("CleanupArtBrush", ("reciclagem-3d", "0,0,1,1"), ("limpeza-light", "0.392,0.115,0.588,0.378")),
    ("CleanupWavesBrush", None, ("limpeza-light", "0,0.72,1,0.28")),
]

# Skins chapadas: o mesmo mapa de papéis do Alto Contraste, com cores fixas no lugar das cores do sistema.
# (skin base, cor por papel, ajustes por chave). Estados e temperaturas vêm da skin base, para não perder o significado.
KEEP = ["SuccessBrush", "WarningBrush", "DangerBrush", "DangerTextBrush", "DangerHoverBrush", "DiskUsedValueBrush",
        "ThermalColdTextBrush", "ThermalNormalTextBrush", "ThermalWarmTextBrush", "ThermalHotTextBrush"]
FLAT = {
    "FullBlack": (0, {"Window": "#000000", "WindowText": "#FFFFFF", "Control": "#161616", "ControlText": "#FFFFFF",
                      "Highlight": "#1AEBFF", "HighlightText": "#000000", "GrayText": "#8A8A8A", "HotTrack": "#1AEBFF"}, {
        "TextSecondaryBrush": "#D0D0D0", "TextMutedBrush": "#B0B0B0", "ProgressTrackBrush": "#2B2B2B", "ToggleOffBrush": "#3A3A3A",
        "GridLineBrush": "#3A3A3A", "GaugeDiskBrush": "#1AEBFF",
    }),
    "FullWhite": (1, {"Window": "#FFFFFF", "WindowText": "#111111", "Control": "#F3F3F3", "ControlText": "#111111",
                      "Highlight": "#0A66CC", "HighlightText": "#FFFFFF", "GrayText": "#8A8A8A", "HotTrack": "#0A66CC"}, {
        "TextSecondaryBrush": "#444444", "TextMutedBrush": "#5C5C5C", "ProgressTrackBrush": "#EAEAEA", "ToggleOffBrush": "#D6D6D6",
        "BorderBrush": "#E3E3E3", "BorderStrongBrush": "#C4C4C4", "BorderControlBrush": "#767676", "GridLineBrush": "#EDEDED",
        "ScrollThumbBrush": "#8A8A8A", "ScrollThumbHoverBrush": "#6E6E6E", "ScrollThumbDragBrush": "#555555",
        "AccentSubtleBrush": "#EEF5FD", "AccentSubtleHoverBrush": "#E0EDFB", "RowSelectedBrush": "#EAF2FC",
        "GaugeDiskBrush": "#0A66CC",
    }),
}
RAW_FLAT = {
    "FullBlack": {"AccentColor": "#1AEBFF", "AccentColorClear": "#001AEBFF", "ProgressGlowColor": "#1AEBFF"},
    "FullWhite": {"AccentColor": "#0A66CC", "AccentColorClear": "#000A66CC", "ProgressGlowColor": "#0A66CC"},
}

NOTES = {
    "Dark": "WinCore Manager — skin Nebula Dark. Gerado por tools/New-ThemeTokens.py; edite a tabela, não este arquivo.",
    "Light": "WinCore Manager — skin Nebula Light. Gerado por tools/New-ThemeTokens.py; edite a tabela, não este arquivo.",
    "HighContrast": "Cores do esquema de contraste do Windows. Gerado por tools/New-ThemeTokens.py; edite a tabela, não este arquivo.",
    "FullBlack": "WinCore Manager — skin Full Black. Gerado por tools/New-ThemeTokens.py; edite a tabela, não este arquivo.",
    "FullWhite": "WinCore Manager — skin Full White. Gerado por tools/New-ThemeTokens.py; edite a tabela, não este arquivo.",
}

for theme in ["Dark", "Light", "HighContrast", "FullBlack", "FullWhite"]:
    system_colors = theme == "HighContrast"
    contrast = system_colors or theme in FLAT  # sem gradientes, sem arte, medidor plano
    base, roles, fixed = FLAT.get(theme, (None, None, {}))
    index = {"Dark": 0, "Light": 1}.get(theme, 2)

    def role_color(name):
        return sys_color(name) if system_colors else roles[name]
    out = ['<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"',
           '                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"',
           '                    xmlns:sys="clr-namespace:System;assembly=System.Runtime">',
           f"    <!-- {NOTES[theme]} -->"]
    for entry in SOLID:
        if isinstance(entry, str):
            out += ["", f"    <!-- {entry} -->"]
            continue
        key, dark, light, system = entry
        if index < 2:
            value = (dark, light)[index]
        elif base is not None and key in KEEP:
            value = (dark, light)[base]
        else:
            value = fixed.get(key) or role_color(system)
        out.append(f'    <SolidColorBrush x:Key="{key}" Color="{value}" />')
    out += ["", "    <!-- gradientes prontos: Controls.xaml e as páginas não declaram cor -->"]
    for key, dark, light, system, points in GRADIENTS:
        if contrast:
            out.append(f'    <SolidColorBrush x:Key="{key}" Color="{role_color(system)}" />')
            continue
        start, end = points.split("|")
        out.append(f'    <LinearGradientBrush x:Key="{key}" StartPoint="{start}" EndPoint="{end}">')
        for stop in (dark, light)[index].split(","):
            color, offset = stop.split()
            out.append(f'        <GradientStop Color="{color}" Offset="{offset}" />')
        out.append("    </LinearGradientBrush>")
    out += ["", "    <!-- cores brutas, sombra de popup e opacidade da arte decorativa -->"]
    for kind, key, dark, light, high in RAW:
        out.append(f'    <{kind} x:Key="{key}">{RAW_FLAT.get(theme, {}).get(key) or (dark, light, high)[index]}</{kind}>')
    out += ["", "    <!-- arte do cartão da Limpeza -->"]
    for key, *skins in ART:
        art = None if contrast else skins[index]
        if art is None:
            out.append(f'    <ImageBrush x:Key="{key}" />')
        else:
            out.append(f'    <ImageBrush x:Key="{key}" ImageSource="{NEBULA}{art[0]}.png" Viewbox="{art[1]}" Stretch="UniformToFill" />')
    out += ["", "    <!-- medidor 3D -->"]
    if contrast:
        out += ['    <DrawingImage x:Key="TechGaugeBezelImage" />', '    <DrawingImage x:Key="TechGaugeNeedleImage" />',
                f'    <SolidColorBrush x:Key="TechGaugeFaceBrush" Color="{role_color("Window")}" />']
    else:
        skin, stops = GAUGE[theme]
        out += [f'    <BitmapImage x:Key="TechGaugeBezelImage" UriSource="{VISUAL}bezel-{skin}.png" />',
                f'    <BitmapImage x:Key="TechGaugeNeedleImage" UriSource="{VISUAL}needle-{skin}.png" />',
                '    <RadialGradientBrush x:Key="TechGaugeFaceBrush" GradientOrigin="0.38,0.3">']
        for stop in stops:
            color, offset = stop.split()
            out.append(f'        <GradientStop Color="{color}" Offset="{offset}" />')
        out.append("    </RadialGradientBrush>")
    out += ["", "    <!-- ícones 3D dos módulos: camadas separadas para movimento leve por transformação WPF -->"]
    if contrast:
        for key, _ in MODULE_ART:
            out.append(f'    <DrawingImage x:Key="{key}" />')
    else:
        skin = ("dark", "light")[index]
        for key, name in MODULE_ART:
            out.append(f'    <BitmapImage x:Key="{key}" UriSource="{VISUAL}{name}-{skin}.png" />')
    out += ["", "    <!-- barra de resultado do Benchmark -->"]
    def solid(key, color):
        out.append(f'    <SolidColorBrush x:Key="ScoreBar{key}" Color="{color}" />')
    if contrast:
        out += ['    <DrawingImage x:Key="ScoreBarFrameImage" />', '    <DrawingImage x:Key="ScoreBarGlassImage" />']
        track, fill, neutral, rim, overflow = SCORE_BAR_FLAT[theme]
        for key, color in zip(["TrackBrush", "FillBrush", "NeutralFillBrush", "RimBrush", "GlowBrush", "OverflowBrush"],
                              [track, fill, neutral, rim, "Transparent", overflow]):
            solid(key, color)
    else:
        skin, gradients = SCORE_BAR[theme]
        out += [f'    <BitmapImage x:Key="ScoreBarFrameImage" UriSource="{VISUAL}bar-rim-{skin}.png" />',
                f'    <BitmapImage x:Key="ScoreBarGlassImage" UriSource="{VISUAL}bar-glass.png" />']
        for key, stops, end in zip(["TrackBrush", "FillBrush", "NeutralFillBrush", "GlowBrush"], gradients, ["0,1", "1,0", "1,0", "1,0"]):
            out.append(f'    <LinearGradientBrush x:Key="ScoreBar{key}" StartPoint="0,0" EndPoint="{end}">')
            for stop in stops.split(","):
                color, offset = stop.split()
                out.append(f'        <GradientStop Color="{color}" Offset="{offset}" />')
            out.append("    </LinearGradientBrush>")
        solid("RimBrush", "Transparent")
        solid("OverflowBrush", "#FFFFFF")
    out += ["", "    <!-- botão primário -->"]
    if contrast:
        for key in ["GlossBrush", "BevelBrush", "DepthBrush", "HoverRimBrush"]:
            out.append(f'    <SolidColorBrush x:Key="PrimaryButton{key}" Color="Transparent" />')
        out += [f'    <SolidColorBrush x:Key="PrimaryButtonPressedBrush" Color="{role_color("HighlightText")}" Opacity="0.18" />',
                '    <TranslateTransform x:Key="PrimaryButtonPressTransform" />']
    else:
        gloss, bevel, depth, hover, pressed = PRIMARY_BUTTON[theme]
        for key, stops in [("GlossBrush", gloss), ("BevelBrush", bevel)]:
            out.append(f'    <LinearGradientBrush x:Key="PrimaryButton{key}" StartPoint="0,0" EndPoint="0,1">')
            for stop in stops.split(","):
                color, offset = stop.split()
                out.append(f'        <GradientStop Color="{color}" Offset="{offset}" />')
            out.append("    </LinearGradientBrush>")
        for key, color in [("DepthBrush", depth), ("HoverRimBrush", hover), ("PressedBrush", pressed)]:
            out.append(f'    <SolidColorBrush x:Key="PrimaryButton{key}" Color="{color}" />')
        out.append('    <TranslateTransform x:Key="PrimaryButtonPressTransform" Y="1" />')
    if not system_colors:
        out.append('    <SolidColorBrush x:Key="{x:Static SystemColors.ControlBrushKey}" Color="Transparent" />')
    out.append("</ResourceDictionary>")
    (THEMES / f"Tokens.{theme}.xaml").write_text("\n".join(out) + "\n", encoding="utf-8")
    print(theme, "ok")
