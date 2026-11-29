using System.IO;
using WinCore.SensorContracts;
using WinCoreManager.Services.Hardware;
using Xunit;

namespace WinCoreManager.Tests;

public sealed class SensorHostIntegrationTests
{
    [Theory]
    [InlineData("snapshot", 1, true)]
    [InlineData("shutdown", 1, false)]
    [InlineData("write_registry", 1, false)]
    [InlineData("snapshot", 0, false)]
    public void Request_requires_version_and_the_single_read_operation(string operation, int version, bool accepted) =>
        Assert.Equal(accepted, SensorProtocol.IsSnapshot(new SensorRequest(operation, version)));

    [Fact]
    public async Task Frame_rejects_an_oversized_message_before_allocating_its_body()
    {
        using var frame = new MemoryStream(new byte[] { 0xff, 0xff, 0xff, 0x7f });
        await Assert.ThrowsAsync<InvalidDataException>(
            () => SensorFrame.ReadAsync<SensorRequest>(frame, SensorProtocol.MaxRequestBytes, default));
        Assert.Equal(4, frame.Position);
    }

    [Fact]
    public void Old_sample_cannot_be_used_as_a_live_temperature()
    {
        var now = DateTimeOffset.UtcNow;
        var snapshot = new WinCore.SensorContracts.SensorSnapshot(now.AddSeconds(-30), "0.2.0", true, "2.2.0", SensorState.Ok, [], null);
        Assert.False(HostTemperatures.IsFresh(snapshot, now));
        Assert.True(HostTemperatures.IsFresh(snapshot with { At = now }, now));
    }
}
