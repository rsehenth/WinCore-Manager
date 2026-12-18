# Nebula — WinCore Manager design system

Internal name; the product remains "WinCore Manager". Direction: deep navy blue, blue-gray outlines, cyan only for emphasis, discreet
art. Visual authority: the three approved mockups (Panel, Updates, Cleanup).

## Where it lives

| Subject | File |
| --- | --- |
| Colors and gradients | `src/WinCoreManager/Themes/Tokens.{Dark,Light,HighContrast}.xaml`, **generated** by `tools/New-ThemeTokens.py` |
| Styles and templates | `Themes/Controls.xaml` |
| Icons | `Themes/Icons.xaml` (included by Controls.xaml) |
| Art | `Assets/Nebula/*.png` (`Resource`) |
| Layout | `Helpers/SplitPanel.cs`, `Helpers/TileGrid.cs`, `Helpers/ArcGauge.cs` |

To change a color, edit the script's table and run `python -I tools/New-ThemeTokens.py`.

## Colors

| Role | Key | Dark | Light |
| --- | --- | --- | --- |
| Background | `WindowBgBrush` | #070F1E | #EEF3FA |
| Sidebar | `SidebarBgBrush` | #091426 | #E3EBF7 |
| Surface | `CardBgBrush` | #0C1B30 | #FFFFFF |
| Elevated surface | `PopupBgBrush`, `ButtonBgBrush` | #14263F | #FFFFFF, #EEF3FB |
| Outline | `BorderBrush` / `BorderStrongBrush` | #1F3A5C / #2F5079 | #D3DFEF / #B3C4DD |
| Text | `TextPrimaryBrush` / `TextSecondaryBrush` | #F1F6FF / #B2C2D8 | #0F1F36 / #44577A |
| Accent (with white text) | `AccentBrush` | #0A72E0 | #0A66CC |
| Cyan | `CyanBrush` | #28B9FF | #0A66CC |
| Success / warning / error | `SuccessBrush` / `WarningBrush` / `DangerTextBrush` | #54E78F / #FFC46A / #FF8998 | #14703A / #8A5200 / #B3261E |

The button accent is slightly darker than the #087FF5 of the package tokens to keep 4.5:1 contrast with white text. `ThemeTests` checks the
WCAG contrast of both skins.

Gradients: `PageGradientBrush`, `SidebarGradientBrush`, `CardGradientBrush`, `TableHeaderBrush`, `PrimaryGradientBrush`, `NavSelectedBrush`,
`HeroBrush`, `Tile{Blue,Purple,Amber,Cyan}Brush`. In high contrast each one becomes a system color, and `ArtOpacity` is 0.

## Measurements and typography

- Segoe UI Variable with Segoe UI as fallback. No font is distributed.
- Page title 30 DIP bold; subtitle 14; section 16 semibold; body 14; caption 12.
- Page margin 28,22,28,24; spacing between blocks 12 to 14; card padding 18.
- Radii: checkbox 4, controls 9, tiles 10, cards 13.
- Button and field: 36 DIP minimum height. Updates table row: 46 (38 in a short window). Table header: 40.

## Components

| Component | How to use it |
| --- | --- |
| Page header | `HeaderedContentControl` with `Style=PageHeader`, `Tag={StaticResource Icon.X}`, `Header` = title + subtitle, `Content` = actions. A null `Tag` hides the icon block. |
| Card | `CardBorder`; numeric summary: `StatCard`; panel with art: `HeroCard` (navy in both skins, `OnHero*` text). |
| Buttons | `AppButton` (default), `PrimaryButton`, `GhostButton`, `DangerButton`, `DangerOutlineButton`. |
| Fields | `TextBox`, `ComboBox`, `CheckBox`, `RadioButton`, `ToggleSwitch` (implicit or named styles). |
| Data | `DataGrid` (virtualization preserved), `TabControl`, `Expander`, `ListBox`, `TreeView`, `ProgressBar`. |
| States | `InfoBanner`, `WarningBanner`, `DangerBanner`, `SuccessBanner`, `*Badge`, `EmptyStateText`. |
| Navigation | `NavRadioButton` / `NavLinkButton`; `Tag` receives the icon geometry. |
| Icon | `<Path Data="{StaticResource Icon.X}" Style="{StaticResource LineIcon}"/>`; the color comes from `TextElement.Foreground`. |

## Responsiveness

- `SplitPanel`: two columns above `Breakpoint`, stacked below it.
- `TileGrid`: as many columns of at least `MinItemWidth` as fit.
- Sidebar: 212 DIP below 1000 width, 248 up to 1439, 280 from 1440. Mountains only with height ≥ 940; the brand signature disappears below 640.
- Summary cards disappear in short windows (Updates < 820, Startup < 700, Uninstaller < 800 height) to preserve the table.

## Rules for new pages

1. Start with the `PageHeader`; group with cards; one primary action per block.
2. No literal color in a page or in `Controls.xaml` (there is a test). Use `DynamicResource`.
3. Never show a number that did not come from a service. No reading: "—" and the real state.
4. State is never conveyed by color alone: pair it with a glyph and text.
5. Remaining SSD life is not occupied space; label the two separately.
6. No BlurEffect, no continuous brightness animation. Shadow only on popups.
7. New text goes into `Strings.resx` and `Strings.en-US.resx`. Text with arguments needs a key prefix that `PresentationText` recognizes.
8. Art is decoration: `IsHitTestVisible="False"` and no text inside the bitmap.
