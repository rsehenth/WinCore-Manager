#Requires -Version 5.1
<#
.SYNOPSIS
Reads and validates the official release notes from the approved commit.
.DESCRIPTION
The notes must be the versioned file docs/releases/v<version>.md read from the approved Git blob, never from the
working tree. The title must be exactly "# WinCore Manager v<version>", the content must be non-empty, the encoding
must be valid UTF-8 and the bilingual sections must keep English first when both are present.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $RepositoryDirectory,
    [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+(?:-rc\.\d+)?$')] [string] $Version,
    [Parameter(Mandatory)] [ValidatePattern('^[0-9a-f]{40}$')] [string] $Commit
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$tag = "v$Version"
$relativePath = "docs/releases/$tag.md"
$repository = (Resolve-Path -LiteralPath $RepositoryDirectory).Path

function New-NotesError([string] $Summary, [string] $Found, [string] $Detail) {
    $lines = @(
        $Summary,
        "Arquivo esperado: $relativePath",
        "Título encontrado: $Found",
        "Título exigido: # WinCore Manager $tag",
        "Commit: $Commit"
    )
    if ($Detail) { $lines += $Detail }
    $lines += 'Corrija as notas no commit oficial, aguarde o CI e prepare a release novamente. Nenhum artefato deve ser assinado com notas inválidas.'
    return ($lines -join [Environment]::NewLine)
}

$entries = @(& git.exe -C $repository --no-replace-objects ls-tree --full-tree $Commit -- $relativePath 2>$null)
if ($LASTEXITCODE -ne 0) {
    throw (New-NotesError 'Não foi possível consultar as notas oficiais no commit aprovado.' '(não verificável)' '')
}
if ($entries.Count -eq 0) {
    throw (New-NotesError 'Notas oficiais ausentes.' '(arquivo ausente)' '')
}
$entry = $entries[0]
$pattern = '^100(?:644|755) blob (?<object>[0-9a-f]{40})\t' + [regex]::Escape($relativePath) + '\z'
if ($entries.Count -ne 1 -or $entry -cnotmatch $pattern) {
    throw (New-NotesError 'Notas oficiais incompatíveis.' '(entrada inválida)' 'As notas devem ser um arquivo comum versionado.')
}
$object = $Matches.object

# Read the approved blob directly, with strict UTF-8 decoding on Windows PowerShell 5.1.
$git = Get-Command git.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if ($null -eq $git) {
    throw (New-NotesError 'Não foi possível localizar git.exe.' '(não verificável)' '')
}
$start = [Diagnostics.ProcessStartInfo]::new($git.Source, "--no-replace-objects cat-file blob $object")
$start.WorkingDirectory = $repository
$start.UseShellExecute = $false
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$start.StandardOutputEncoding = [Text.UTF8Encoding]::new($false, $true)
$start.StandardErrorEncoding = [Text.UTF8Encoding]::new($false, $true)
$process = [Diagnostics.Process]::Start($start)
if ($null -eq $process) {
    throw (New-NotesError 'Não foi possível ler as notas oficiais do commit aprovado.' '(não verificável)' '')
}
try {
    try {
        $notes = $process.StandardOutput.ReadToEnd()
    } catch [Text.DecoderFallbackException] {
        throw (New-NotesError 'Notas oficiais incompatíveis.' '(codificação inválida)' 'As notas devem estar em UTF-8 válido.')
    }
    $null = $process.StandardError.ReadToEnd()
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) {
        throw (New-NotesError 'Não foi possível ler as notas oficiais do commit aprovado.' '(não verificável)' '')
    }
} finally { $process.Dispose() }

$notes = $notes.TrimStart([char]0xfeff)
$validation = $notes.Replace("`r`n", "`n").Replace("`r", "`n")
$heading, $bodyText = $validation -split "`n", 2
$found = if ([string]::IsNullOrWhiteSpace($heading)) { '(linha de título vazia)' } else { $heading.TrimEnd() }
$expected = "# WinCore Manager $tag"
if ($heading -cne $expected) {
    throw (New-NotesError 'Notas oficiais incompatíveis.' $found 'O título deve ser a primeira linha do arquivo e incluir o prefixo v da tag.')
}
if ([string]::IsNullOrWhiteSpace($bodyText)) {
    throw (New-NotesError 'Notas oficiais incompatíveis.' $found 'O conteúdo após o título deve ser não vazio.')
}

# Keep the existing bilingual structure: English precedes Portuguese when both headings are present.
$english = [regex]::Match($notes, '(?m)^## English[ \t]*\r?$')
$portuguese = [regex]::Match($notes, '(?m)^## (?:Português|Portuguese)[ \t]*\r?$')
if ($english.Success -and $portuguese.Success -and $english.Index -gt $portuguese.Index) {
    throw (New-NotesError 'Notas oficiais incompatíveis.' $found 'A seção ## English deve preceder a seção em português.')
}

Write-Output $notes
