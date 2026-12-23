using System.Windows;
using System.Windows.Media;

namespace WinCoreManager.Components;

/// <summary>
/// Arte 3D de um componente (<c>HardwareArt.{Kind}</c>) nos temas que a definem; nos temas estáticos e no alto contraste,
/// o símbolo vetorial de mesmo nome. A imagem é um recurso de tema compartilhado e acompanha a troca de tema.
/// </summary>
public sealed class HardwareGlyph : WcSymbol
{
    private static readonly DependencyProperty ArtProperty = DependencyProperty.Register("Art", typeof(ImageSource),
        typeof(HardwareGlyph), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    static HardwareGlyph() => KindProperty.OverrideMetadata(typeof(HardwareGlyph),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender, static (target, e) =>
            ((HardwareGlyph)target).SetResourceReference(ArtProperty, "HardwareArt." + (string)e.NewValue)));

    protected override void OnRender(DrawingContext dc)
    {
        if (GetValue(ArtProperty) is ImageSource art) dc.DrawImage(art, new Rect(0, 0, ActualWidth, ActualHeight));
        else base.OnRender(dc);
    }
}
