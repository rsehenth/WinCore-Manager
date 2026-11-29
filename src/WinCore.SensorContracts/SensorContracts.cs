using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace WinCore.SensorContracts;

public enum SensorState { Ok, Unavailable, Restricted, Unsupported, Error }
public enum SensorArea { Cpu, Motherboard }

public sealed record SensorReading(
    string Id, SensorArea Area, string Label, double? Celsius, SensorState State, string? Reason,
    string HardwareId, string HardwareName);

public sealed record SensorSnapshot(
    DateTimeOffset At, string HostVersion, bool Elevated, string? PawnIoVersion,
    SensorState PawnIoState, IReadOnlyList<SensorReading> Readings, string? Error);

public sealed record SensorRequest(string Op, int Version);
public sealed record SensorResponse(bool Ok, SensorSnapshot? Snapshot, string? Error, int ProtocolVersion);

public static class SensorProtocol
{
    public const int Version = 1;
    public const string HostVersion = "0.3.0";
    public const string HostExecutable = "WinCore.SensorHost.exe";
    public const string WindowsMonoHelper = "MonoPosixHelper.dll";
    public const string WindowsLibMonoHelper = "libMonoPosixHelper.dll";
    public const string Snapshot = "snapshot";
    public const string Status = "status";
    public const int MaxRequestBytes = 256;
    public const int MaxResponseBytes = 128 * 1024;
    public const int MaxReadings = 512;

    public static bool IsSnapshot(SensorRequest? request) => request is { Version: Version, Op: Snapshot };

    public static string PipeName(string userSid, int sessionId) =>
        FormattableString.Invariant($"WinCore.SensorHost.Integrated.v{Version}.{userSid}.{sessionId}");
}

public static class SensorFrame
{
    private static JsonTypeInfo<T> TypeInfo<T>() =>
        SensorWireJson.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T> ??
        throw new InvalidDataException("Unsupported sensor frame type.");

    public static async Task<T> ReadAsync<T>(Stream stream, int limit, CancellationToken token)
    {
        var header = new byte[sizeof(int)];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > limit)
            throw new InvalidDataException("Invalid sensor frame length.");

        var body = new byte[length];
        await stream.ReadExactlyAsync(body, token).ConfigureAwait(false);
        return JsonSerializer.Deserialize(body, TypeInfo<T>()) ?? throw new InvalidDataException("Empty sensor frame.");
    }

    public static async Task WriteAsync<T>(Stream stream, T value, int limit, CancellationToken token)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(value, TypeInfo<T>());
        if (body.Length == 0 || body.Length > limit)
            throw new InvalidDataException("Sensor frame exceeds its limit.");

        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        await stream.WriteAsync(header, token).ConfigureAwait(false);
        await stream.WriteAsync(body, token).ConfigureAwait(false);
    }
}

[JsonSourceGenerationOptions(MaxDepth = 12, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    AllowDuplicateProperties = false)]
[JsonSerializable(typeof(SensorRequest))]
[JsonSerializable(typeof(SensorResponse))]
internal partial class SensorWireJson : JsonSerializerContext;
