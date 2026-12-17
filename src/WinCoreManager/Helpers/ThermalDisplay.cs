using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;

namespace WinCoreManager.Helpers;

public enum ThermalBand { Cold, Normal, Warm, Hot }

/// <summary>Temperatura de um medidor do Painel: texto da cápsula, faixa (só apresentação) e a faixa por extenso.</summary>
internal sealed record ThermalDisplay(string Text, ThermalBand? Band, string Detail)
{
    public static ThermalDisplay From(HardwareReading? reading)
    {
        if (reading is { State: ReadingState.Available, Value: double celsius })
        {
            // A faixa usa o mesmo inteiro que é exibido, para a cor nunca contradizer o número.
            var shown = Math.Round(celsius, MidpointRounding.AwayFromZero) + 0d; // + 0d: evita "-0"
            var band = shown < 40 ? ThermalBand.Cold : shown <= 70 ? ThermalBand.Normal : shown <= 84 ? ThermalBand.Warm : ThermalBand.Hot;
            return new(FormattableString.Invariant($"{shown:0} °C"), band, LocalizationService.Source($"Dashboard.Thermal.{band}"));
        }
        // Rotulado para "Acesso restrito" não parecer referir-se ao uso mostrado no medidor.
        return new("— °C", null, reading is null
            ? LocalizationService.Source("Dashboard.Thermal.Unavailable")
            : LocalizationService.Source("Dashboard.Temperature", reading.Display));
    }
}
