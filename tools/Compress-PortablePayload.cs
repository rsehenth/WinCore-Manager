using System.IO.Compression;

var payload = Path.GetFullPath(args[0]);
var output = args[1];

using var archive = ZipFile.Open(output, ZipArchiveMode.Create);
archive.CreateEntry("WinCoreManager/Data/");

// Preserve the publishing layout while using the SDK's strongest DEFLATE level.
var options = new EnumerationOptions
{
    AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
    IgnoreInaccessible = false,
    RecurseSubdirectories = true
};
foreach (var file in Directory.EnumerateFiles(payload, "*", options).Order(StringComparer.Ordinal))
{
    var relative = Path.GetRelativePath(payload, file).Replace(Path.DirectorySeparatorChar, '/');
    archive.CreateEntryFromFile(file, $"WinCoreManager/{relative}", CompressionLevel.SmallestSize);
}
