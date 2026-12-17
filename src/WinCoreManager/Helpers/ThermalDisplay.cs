using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Helpers;

public enum ThermalBand { Cold, Normal, Warm, Hot }

/// <summary>Temperatura de um medidor do Painel: texto da cápsula, faixa (só apresentação) e a faixa por extenso.</summary>
internal sealed record ThermalDisplay(string Text, ThermalBand? Band, string Detail)
{
    public static ThermalDisplay From(HardwareReading? reading)
    {
        if (reading is { State: ReadingState.Available, Value: double celsius } && double.IsFinite(celsius))
        {
            var band = BandFor(celsius);
            var rounded = Math.Round(celsius, MidpointRounding.AwayFromZero) + 0d; // + 0d: evita "-0"
            // Mantém o inteiro habitual, salvo quando ele indicaria outra faixa térmica.
            var shown = BandFor(rounded) == band ? rounded : celsius;
            return new(string.Create(LocalizationService.Current.Culture, $"{shown} °C"), band,
                LocalizationService.Source($"Dashboard.Thermal.{band}"));
        }
        // Rotulado para "Acesso restrito" não parecer referir-se ao uso mostrado no medidor.
        return new("— °C", null, reading is null or { State: ReadingState.Available }
            ? LocalizationService.Source("Dashboard.Thermal.Unavailable")
            : LocalizationService.Source("Dashboard.Temperature", reading.Display));
    }

    private static ThermalBand BandFor(double celsius) => celsius < 40 ? ThermalBand.Cold
        : celsius <= 70 ? ThermalBand.Normal
        : celsius <= 84 ? ThermalBand.Warm
        : ThermalBand.Hot;
}
