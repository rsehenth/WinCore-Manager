[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Translations,
    [string] $Source = (Join-Path $PSScriptRoot '../../src/WinCoreManager/Localization/Strings.en-US.resx'),
    [string] $Output = (Join-Path $PSScriptRoot '../../src/WinCoreManager/Localization/Strings.es.resx')
)

$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)

[xml] $catalog = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $Source).Path, $utf8)
$entries = @($catalog.root.data)
$files = Get-ChildItem -LiteralPath (Resolve-Path -LiteralPath $Translations).Path -Filter 't-*.txt' | Sort-Object Name
if ($files.Count -eq 0) { throw 'No translation batches found.' }

$values = New-Object System.Collections.Generic.List[string]
foreach ($file in $files) {
    foreach ($line in [IO.File]::ReadAllLines($file.FullName, $utf8)) {
        $values.Add($line.Replace('\n', "`n").Replace('\t', "`t"))
    }
}
if ($values.Count -ne $entries.Count) {
    throw "Translation count $($values.Count) differs from the source catalog count $($entries.Count)."
}

$placeholder = [regex] '\{(\d+)(?:,-?\d+)?(?::([^{}]*))?\}'
for ($i = 0; $i -lt $entries.Count; $i++) {
    $key = [string] $entries[$i].name
    $sourceValue = [string] $entries[$i].value
    $value = $values[$i]
    if ([string]::IsNullOrWhiteSpace($value)) { throw "Empty translation for $key." }
    $expected = @($placeholder.Matches($sourceValue) | ForEach-Object Value)
    $actual = @($placeholder.Matches($value) | ForEach-Object Value)
    if (($expected -join "`n") -cne ($actual -join "`n")) {
        throw "Placeholder mismatch for $key."
    }
}

function Escape([string] $text) {
    $text.Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;')
}

$builder = New-Object System.Text.StringBuilder
[void] $builder.AppendLine("<?xml version='1.0' encoding='utf-8'?>")
[void] $builder.AppendLine('<root>')
[void] $builder.AppendLine('  <resheader name="resmimetype">')
[void] $builder.AppendLine('    <value>text/microsoft-resx</value>')
[void] $builder.AppendLine('  </resheader>')
[void] $builder.AppendLine('  <resheader name="version">')
[void] $builder.AppendLine('    <value>2.0</value>')
[void] $builder.AppendLine('  </resheader>')
[void] $builder.AppendLine('  <resheader name="reader">')
[void] $builder.AppendLine('    <value>System.Resources.ResXResourceReader, System.Windows.Forms</value>')
[void] $builder.AppendLine('  </resheader>')
[void] $builder.AppendLine('  <resheader name="writer">')
[void] $builder.AppendLine('    <value>System.Resources.ResXResourceWriter, System.Windows.Forms</value>')
[void] $builder.AppendLine('  </resheader>')
for ($i = 0; $i -lt $entries.Count; $i++) {
    $key = Escape ([string] $entries[$i].name)
    [void] $builder.AppendLine("  <data name=`"$key`" xml:space=`"preserve`">")
    [void] $builder.AppendLine('    <value>' + (Escape $values[$i]) + '</value>')
    [void] $builder.AppendLine('  </data>')
}
[void] $builder.AppendLine('</root>')

[IO.File]::WriteAllText($Output, $builder.ToString(), $utf8)
Write-Host "Wrote $($entries.Count) entries to $Output"
