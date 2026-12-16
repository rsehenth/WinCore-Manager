using System.Globalization;
using System.Text;

namespace WinCoreManager.Models.Network;

public static class MacAddress
{
    public const int MaxBytes = 8;

    public static string? Format(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes) return null;
        var text = new StringBuilder(bytes.Length * 3);
        for (var index = 0; index < bytes.Length; index++)
        {
            if (index > 0) text.Append(':');
            text.Append(bytes[index].ToString("X2", CultureInfo.InvariantCulture));
        }
        return text.ToString();
    }

    public static bool TryParse(string? text, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrWhiteSpace(text)) return false;
        var tokens = text.Split([':', '-', '.', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 1 && tokens[0].Length is 12 or 16 && tokens[0].Length % 2 == 0)
        {
            tokens = Enumerable.Range(0, tokens[0].Length / 2).Select(i => tokens[0].Substring(i * 2, 2)).ToArray();
        }
        if (tokens.Length == 0 || tokens.Length > MaxBytes) return false;
        var parsed = new byte[tokens.Length];
        for (var index = 0; index < tokens.Length; index++)
        {
            if (tokens[index].Length != 2 ||
                !byte.TryParse(tokens[index], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out parsed[index]))
            {
                return false;
            }
        }
        bytes = parsed;
        return true;
    }

    public static bool IsLocallyAdministered(ReadOnlySpan<byte> bytes) => bytes.Length > 0 && (bytes[0] & 0x02) != 0;

    public static bool IsMulticast(ReadOnlySpan<byte> bytes) => bytes.Length > 0 && (bytes[0] & 0x01) != 0;
}
