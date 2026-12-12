using WinCoreManager.Models;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.Services;

public static partial class WingetTableParser
{
    internal static IReadOnlyList<WinGetPackage> ParseAppSearch(string output, string source, out bool partial)
    {
        var rows = ReadCatalogRows(output, inventory: false, out var hasTable, out partial);
        partial |= !hasTable;
        if (!WinGetTrust.IsAllowedSource(source)) { partial = true; return []; }
        var result = new List<WinGetPackage>();
        foreach (var group in rows.Where(row => row.Source.Length == 0 || row.Source == source)
            .GroupBy(row => row.Id, StringComparer.OrdinalIgnoreCase))
        {
            var candidates = group.DistinctBy(row => (row.Id, row.Name, row.Version)).Take(2).ToArray();
            if (candidates is not [var row]) { partial = true; continue; }
            result.Add(new() { Id = row.Id, Source = source, Name = row.Name, AvailableVersion = IsUnknownVersion(row.Version) ? "" : row.Version });
        }
        partial |= rows.Any(row => row.Source.Length > 0 && row.Source != source);
        return result;
    }

    internal static IReadOnlyDictionary<string, EssentialDetection>? ParseAppInventory(string output, string source, out bool complete)
    {
        complete = false;
        if (!WinGetTrust.IsAllowedSource(source)) return null;
        var lines = AnsiEscape().Replace(output, "").Split('\n');
        var rows = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var starts = Array.Empty<int>();
        var sourceColumn = -1;
        var partial = false;
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            var separator = line.Trim();
            if (starts.Length == 0)
            {
                if (separator.Length < 15 || separator.Any(ch => ch != '-')) continue;
                var header = lines[i - 1].TrimEnd();
                var columns = PaddedColumns().Matches(header);
                if (columns.Count is < 3 or > 5 ||
                    !columns[1].Value.Equals("Id", StringComparison.OrdinalIgnoreCase)) continue;
                starts = columns.Select(column => DisplayWidth(header[..column.Index])).ToArray();
                // The invocation is scoped to a trusted source. Some versions omit the Source column
                // entirely and some leave it blank. A populated column must agree with the scope.
                sourceColumn = columns.Count == 5 || columns.Count == 4 &&
                    columns[3].Value is ("Source" or "Origem" or "Fonte" or "Quelle" or "Origen") ? columns.Count - 1 : -1;
                continue;
            }
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (char.IsAsciiDigit(separator[0]) && (separator.EndsWith(" upgrades available.", StringComparison.Ordinal) ||
                separator.EndsWith(" atualizações disponíveis.", StringComparison.Ordinal) ||
                separator.EndsWith(" actualizaciones disponibles.", StringComparison.Ordinal))) continue;
            var fields = SplitRow(line, starts, minimumFields: 3);
            if (fields is null || string.IsNullOrWhiteSpace(fields[0]) || !AppPackageIdentity.IsValid(fields[1], source) ||
                sourceColumn >= 0 && fields[sourceColumn] is { Length: > 0 } origin &&
                !string.Equals(origin, source, StringComparison.OrdinalIgnoreCase))
            {
                partial = true;
                continue;
            }
            // A complete ID is sufficient evidence even if the display name or version was ellipsized.
            if (!rows.TryGetValue(fields[1], out var versions))
                rows.Add(fields[1], versions = new(StringComparer.OrdinalIgnoreCase));
            if (IsSafePresentationField(fields[2], 128) && !IsUnknownVersion(fields[2])) versions.Add(fields[2]);
        }
        if (starts.Length == 0) return null;
        complete = rows.Count > 0 && !partial;
        return rows.ToDictionary(row => row.Key,
            row => new EssentialDetection(EssentialState.Installed, row.Value.Count == 1 ? row.Value.Single() : null),
            StringComparer.OrdinalIgnoreCase);
    }

    internal static (WinGetPackage Package, string? Publisher)? ReadExactApp(string output, AppPackageIdentity identity)
    {
        var target = $"[{identity.Id}]";
        var lines = AnsiEscape().Replace(output, "").Split('\n').Select(line => line.Trim()).ToArray();
        var matches = lines.Select((line, index) => (line, index)).Where(item =>
            (item.line.StartsWith("Found ", StringComparison.Ordinal) || item.line.StartsWith("Encontrado ", StringComparison.Ordinal) ||
                item.line.StartsWith("Se encontró ", StringComparison.Ordinal)) &&
            item.line.EndsWith(target, StringComparison.Ordinal)).Take(2).ToArray();
        if (matches is not [(var heading, var start)]) return null;
        var name = heading[(heading.IndexOf(' ') + 1)..^target.Length].Trim();
        if (!IsSafePresentationField(name, 300)) return null;

        // These fields appear immediately after the heading, before the free-form manifest description.
        string? version = null;
        string? publisher = null;
        foreach (var line in lines.Skip(start + 1).Take(4))
        {
            if (line.StartsWith("Version: ", StringComparison.Ordinal) || line.StartsWith("Versão: ", StringComparison.Ordinal) ||
                line.StartsWith("Versión: ", StringComparison.Ordinal))
                version ??= line[(line.IndexOf(':') + 1)..].Trim();
            else if (line.StartsWith("Publisher: ", StringComparison.Ordinal) || line.StartsWith("Fornecedor: ", StringComparison.Ordinal) ||
                line.StartsWith("Editor: ", StringComparison.Ordinal) || line.StartsWith("Fabricante: ", StringComparison.Ordinal) ||
                line.StartsWith("Publicador: ", StringComparison.Ordinal))
                publisher ??= line[(line.IndexOf(':') + 1)..].Trim();
            else if (version is not null) break;
        }
        return (new() { Id = identity.Id, Source = identity.Source, Name = name,
            AvailableVersion = version is not null && IsSafePresentationField(version, 128) && !IsUnknownVersion(version) ? version : "" },
            publisher is not null && IsSafePresentationField(publisher, 200) ? publisher : null);
    }

    private static List<(string Name, string Id, string Version, string Source)> ReadCatalogRows(
        string output, bool inventory, out bool hasTable, out bool partial)
    {
        var rows = new List<(string, string, string, string)>();
        hasTable = false;
        partial = false;
        var lines = AnsiEscape().Replace(output, "").Split('\n');
        for (var index = 1; index < lines.Length; index++)
        {
            var separator = lines[index].Trim();
            if (separator.Length < 15 || separator.Any(ch => ch != '-')) continue;
            var header = lines[index - 1];
            var columns = HeaderWords().Matches(header);
            if (columns.Count is < 3 or > 5 || columns[0].Value is not ("Name" or "Nome" or "Nombre") ||
                !columns[1].Value.Equals("Id", StringComparison.OrdinalIgnoreCase) ||
                columns[2].Value is not ("Version" or "Versão" or "Versión"))
                continue;
            var sourceColumn = columns.Select((match, i) => (match, i))
                .Where(value => value.match.Value is "Source" or "Origem" or "Fonte" or "Origen").Select(value => value.i).DefaultIfEmpty(-1).First();
            var validColumns = columns.Count == 3 || columns.Count == 4 && (sourceColumn == 3 ||
                inventory && columns[3].Value is ("Available" or "Disponível" or "Disponible")) ||
                inventory && columns.Count == 5 && sourceColumn == 4 &&
                columns[3].Value is ("Available" or "Disponível" or "Disponible");
            if (!validColumns) continue;
            if (hasTable) { partial = true; break; }
            hasTable = true;
            var starts = columns.Select(column => DisplayWidth(header[..column.Index])).ToArray();
            while (++index < lines.Length && !string.IsNullOrWhiteSpace(lines[index]))
            {
                var line = lines[index].TrimEnd('\r');
                if (line.StartsWith('<') && line.EndsWith('>') || inventory && char.IsAsciiDigit(line[0]) &&
                    (line.EndsWith(" upgrades available.", StringComparison.Ordinal) ||
                     line.EndsWith(" atualizações disponíveis.", StringComparison.Ordinal) ||
                     line.EndsWith(" actualizaciones disponibles.", StringComparison.Ordinal))) break;
                var fields = SplitRow(line, starts, minimumFields: 3);
                if (fields is null || !AppPackageIdentity.IsValid(fields[1], "winget") ||
                    !IsSafePresentationField(fields[0], 300) || !IsSafePresentationField(fields[2], 128) ||
                    sourceColumn >= 0 && !WinGetTrust.IsAllowedSource(fields[sourceColumn]))
                {
                    partial = true;
                    continue;
                }
                rows.Add((fields[0], fields[1], fields[2], sourceColumn >= 0 ? fields[sourceColumn] : ""));
            }
        }
        return rows;
    }

    private static bool IsSafePresentationField(string value, int limit) => value.Length <= limit && IsCompleteField(value) &&
        !value.Any(ch => char.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.Format);
}
