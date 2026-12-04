using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace WinCoreManager.Services.Hardware;

internal sealed record SmbiosBoard(string? Manufacturer, string? Model, string? Version);
internal sealed record SmbiosBios(string? Manufacturer, string? Version, string? Date);
internal sealed record SmbiosReading(ReadingState State, SmbiosBoard? Board = null, SmbiosBios? Bios = null);
internal interface ISmbiosReader { SmbiosReading Read(); }

internal sealed partial class WindowsSmbios : ISmbiosReader
{
    private const uint RawSmbios = 0x52534D42; // 'RSMB'
    private const int HeaderSize = 8;
    private const int MaxTableSize = 4 * 1024 * 1024;

    public unsafe SmbiosReading Read()
    {
        var size = GetSystemFirmwareTable(RawSmbios, 0, null, 0);
        if (size == 0) return new(NativeFailure());
        if (size is < HeaderSize or > MaxTableSize) return new(ReadingState.Error);

        var bytes = new byte[size];
        fixed (byte* buffer = bytes)
        {
            var read = GetSystemFirmwareTable(RawSmbios, 0, buffer, size);
            if (read == 0) return new(NativeFailure());
            return read <= size ? Parse(bytes.AsSpan(0, (int)read)) : new(ReadingState.Error);
        }
    }

    private static ReadingState NativeFailure() => Marshal.GetLastPInvokeError() switch
    {
        5 => ReadingState.Restricted,
        1 or 50 or 1168 => ReadingState.Unsupported,
        _ => ReadingState.Error
    };

    internal static SmbiosReading Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < HeaderSize) return new(ReadingState.Error);
        var tableLength = BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
        if (tableLength > bytes.Length - HeaderSize) return new(ReadingState.Error);
        var table = bytes.Slice(HeaderSize, (int)tableLength);
        var boards = new List<SmbiosBoard>();
        var legacyBoards = new List<SmbiosBoard>();
        var bios = new List<SmbiosBios>();

        while (!table.IsEmpty)
        {
            if (table.Length < 4 || table[1] < 4 || table[1] > table.Length) return new(ReadingState.Error);
            var record = table[..table[1]];
            var strings = table[record.Length..];
            var end = strings.IndexOf("\0\0"u8);
            if (end < 0) return new(ReadingState.Error);
            if (record[0] == 127) break;
            var text = strings[..(end + 1)];
            if (record[0] == 0 && record.Length >= 9)
                bios.Add(new(ReadText(text, record[4]), ReadText(text, record[5]), ReadText(text, record[8])));
            if (record[0] == 2 && record.Length >= 8)
            {
                var board = new SmbiosBoard(ReadText(text, record[4]), ReadText(text, record[5]), ReadText(text, record[6]));
                if (record.Length > 13 && record[13] == 0x0a) boards.Add(board);
                else if (record.Length <= 13 || record[13] is 1 or 2) legacyBoards.Add(board);
            }
            table = strings[(end + 2)..];
        }

        var boardIdentity = boards is [var main] ? main : boards.Count == 0 && legacyBoards is [var only] ? only : null;
        var biosIdentity = bios is [var firmware] ? firmware : null;
        return new(boardIdentity is null && biosIdentity is null ? ReadingState.NoReading : ReadingState.Available, boardIdentity, biosIdentity);
    }

    private static string? ReadText(ReadOnlySpan<byte> strings, byte index)
    {
        for (var current = 1; index > 0 && !strings.IsEmpty; current++)
        {
            var end = strings.IndexOf((byte)0);
            if (end < 0) break;
            if (current == index)
                return end <= 512 ? Encoding.UTF8.GetString(strings[..end]) : null;
            strings = strings[(end + 1)..];
        }
        return null;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static unsafe partial uint GetSystemFirmwareTable(uint provider, uint tableId, byte* buffer, uint size);
}
