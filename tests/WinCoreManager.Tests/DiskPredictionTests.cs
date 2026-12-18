using System.Buffers.Binary;
using WinCoreManager.Localization;
using WinCoreManager.Services.Hardware;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed partial class TelemetryRc4Tests
{
    [Theory]
    [InlineData(0, 516, 0u, "NoFailure")]
    [InlineData(0, 516, 1u, "Failure")]
    [InlineData(0, 4, 256u, "Failure")]
    [InlineData(0, 3, 0u, "Error")]
    [InlineData(50, 0, 0u, "Unsupported")]
    [InlineData(1, 0, 0u, "Unsupported")]
    [InlineData(1117, 0, 0u, "Error")]
    [InlineData(1167, 0, 0u, "Unavailable")]
    public void Native_prediction_distinguishes_the_result_from_query_state(int error, uint written, uint flag, string label)
    {
        // Windows SDK ntddstor.h: ULONG prediction flag followed by 512 vendor bytes.
        var response = new byte[516];
        BinaryPrimitives.WriteUInt32LittleEndian(response, flag);
        var prediction = WindowsSmart.DecodePrediction(
            error == 0 ? ReadingState.Available : WindowsDiskTemperatures.Error(error), response, written);
        var sample = WindowsSmart.ParseAta([], prediction.PredictsFailure, true, 32) with { FailurePrediction = prediction };
        var row = Row(sample, "HDD");
        Assert.Equal(LocalizationService.Source($"DiskHealth.Prediction.{label}"), row.PredictionStatus);
        Assert.Equal(label == "Failure" ? DiskHealthState.Critical : DiskHealthState.Unknown, row.HealthState);
        Assert.False(row.HasRemaining);
        Assert.Equal(32, sample.Celsius);
        Assert.DoesNotContain(WindowsSmart.AtaSource, row.ReadState);
    }

    [Fact]
    public void Sata_ssd_only_shows_a_percentage_for_valid_solid_state_endurance_data()
    {
        var page = new byte[512];
        page[0] = 1;
        page[2] = 7;
        page[8] = 19;
        page[15] = 0xc0;
        var known = Row(new(ReadingState.Available, DiskHealthState.Healthy, WindowsSmart.AtaSource, [],
            RemainingLife: WindowsSmart.RemainingEndurance(WindowsSmart.ParseAtaEndurance(page)))
        {
            WearSource = WindowsSmart.AtaEnduranceSource,
            WearState = ReadingState.Available,
        }, "SSD SATA");
        Assert.Equal("81%", known.Remaining);
        Assert.Equal("DiskHealth.AtaExplanation", known.LifeExplanationKey);

        page[15] = 0x80;
        var unknown = Row(new(ReadingState.Available, DiskHealthState.Healthy, WindowsSmart.AtaSource, [],
            RemainingLife: WindowsSmart.RemainingEndurance(WindowsSmart.ParseAtaEndurance(page))), "SSD SATA");
        Assert.Equal(LocalizationService.Source("DiskHealth.LifeNotReported"), unknown.Remaining);
        Assert.False(unknown.HasRemaining);
    }

    private static DiskHealthRow Row(DiskHealthSample sample, string type)
    {
        var name = LocalizationService.Source("Message.Type");
        return new(new PhysicalDiskHealth(new HardwareDevice("disk/0", HardwareKind.Disk, "Fixture",
            [HardwareReading.Create("disk/0", name, type, "Fixture", DateTimeOffset.Now)]), sample));
    }
}
