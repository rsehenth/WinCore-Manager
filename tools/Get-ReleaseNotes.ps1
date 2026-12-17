#Requires -Version 5.1
<#
.SYNOPSIS
Reads and validates the official release notes from the approved commit.
.DESCRIPTION
The notes must be the versioned file docs/releases/v<version>.md read from the approved Git blob, never from the
working tree. The title must be exactly "# WinCore Manager v<version>", the content must be non-empty, the encoding
must be valid UTF-8. Releases after 1.1.0 use the bilingual template in the notes and the current changelog entry.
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
    $expectedTitle = if ($relativePath -ceq 'CHANGELOG.md') { "## $Version - <status>" } else { "# WinCore Manager $tag" }
    $lines = @(
        $Summary,
        "Arquivo esperado: $relativePath",
        "Título encontrado: $Found",
        "Título exigido: $expectedTitle",
        "Commit: $Commit"
    )
    if ($Detail) { $lines += $Detail }
    $lines += 'Corrija as notas no commit oficial, aguarde o CI e prepare a release novamente. Nenhum artefato deve ser assinado com notas inválidas.'
    return ($lines -join [Environment]::NewLine)
}

function Read-EditorialBlob([string] $relativePath) {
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
        $reader = [IO.StreamReader]::new($process.StandardOutput.BaseStream, $start.StandardOutputEncoding, $false)
        try {
            $content = $reader.ReadToEnd()
        } catch [Text.DecoderFallbackException] {
            throw (New-NotesError 'Notas oficiais incompatíveis.' '(codificação inválida)' 'As notas devem estar em UTF-8 válido.')
        } finally { $reader.Dispose() }
        $null = $process.StandardError.ReadToEnd()
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) {
            throw (New-NotesError 'Não foi possível ler as notas oficiais do commit aprovado.' '(não verificável)' '')
        }
    } finally { $process.Dispose() }
    return $content
}

function Get-EditorialSections([string] $Body, [string] $Prefix, [string[]] $Allowed) {
    $lastSection = -1
    $hasContent = $false
    $seen = [Collections.Generic.List[int]]::new()
    foreach ($line in ($Body -split "`n")) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        if ($line -match "^$Prefix (?<name>[^#]+?)\s*$") {
            $section = [array]::IndexOf($Allowed, $Matches.name)
            if ($section -le $lastSection) {
                throw (New-NotesError 'Notas oficiais incompatíveis.' $found 'Use os títulos do template no idioma da seção, na ordem indicada e sem duplicatas.')
            }
            if ($lastSection -ge 0 -and !$hasContent) {
                throw (New-NotesError 'Notas oficiais incompatíveis.' $found 'Omita as seções vazias.')
            }
            $seen.Add($section)
            $lastSection = $section
            $hasContent = $false
            continue
        }
        if ($lastSection -lt 0 -or
            $line -match '^\s*#|^ {0,3}(?:=+|-+)\s*$|<!--|</?h[1-6]\b|^\s*(?:[-*+]\s+)?<(?!https?://)[^>]+>\s*$') {
            throw (New-NotesError 'Notas oficiais incompatíveis.' $found 'Use as seções do template e remova instruções e marcadores de preenchimento.')
        }
        if ($line -notmatch '^\s*(?:[-*+]|\d+[.)])\s*$') { $hasContent = $true }
    }
    if (!$hasContent) {
        throw (New-NotesError 'Notas oficiais incompatíveis.' $found 'Cada idioma precisa de pelo menos uma seção preenchida. Omita as seções vazias.')
    }
    return $seen
}

function Assert-BilingualEditorialBody([string] $Body, [string] $LanguagePrefix) {
    $languages = [regex]::Matches($Body, "(?m)^$LanguagePrefix (?<name>[^`n]+)$")
    if ($languages.Count -ne 2 -or
        $languages[0].Groups['name'].Value -cne 'English (EN-US)' -or
        $languages[1].Groups['name'].Value -cne 'Português Brasil (PT-BR)' -or
        ![string]::IsNullOrWhiteSpace($Body.Substring(0, $languages[0].Index))) {
        throw (New-NotesError 'Notas oficiais incompatíveis.' $found 'Use somente English (EN-US) primeiro e Português Brasil (PT-BR) em segundo.')
    }
    $englishStart = $languages[0].Index + $languages[0].Length
    $portugueseStart = $languages[1].Index + $languages[1].Length
    $english = $Body.Substring($englishStart, $languages[1].Index - $englishStart)
    $portuguese = $Body.Substring($portugueseStart)
    $sectionPrefix = "$LanguagePrefix#"
    $englishSections = @(Get-EditorialSections $english $sectionPrefix @("What's New", 'Improvements', 'Bug Fixes', 'Security', 'Downloads'))
    $portugueseSections = @(Get-EditorialSections $portuguese $sectionPrefix @('Novidades', 'Melhorias', 'Correções', 'Segurança', 'Downloads'))
    if (($englishSections -join ',') -cne ($portugueseSections -join ',')) {
        throw (New-NotesError 'Notas oficiais incompatíveis.' $found 'Preencha as mesmas seções nos dois idiomas.')
    }
}

$notes = Read-EditorialBlob $relativePath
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

# The editorial policy starts after 1.1.0, including prereleases of subsequent versions.
if ([version]($Version.Split('-')[0]) -gt [version]'1.1.0') {
    Assert-BilingualEditorialBody $bodyText '##'

    $relativePath = 'CHANGELOG.md'
    $found = '(entrada ausente ou duplicada)'
    $changelog = (Read-EditorialBlob $relativePath).TrimStart([char]0xfeff).Replace("`r`n", "`n").Replace("`r", "`n")
    $versionHeading = [regex]::Escape($Version)
    $entryPattern = "(?ms)^(?<title>## $versionHeading(?: - [^`n]+)?)[ `t]*`n(?<body>.*?)(?=^## \d+\.\d+\.\d+(?:-rc\.\d+)?(?: - [^`n]+)?[ `t]*$|\z)"
    $entries = [regex]::Matches($changelog, $entryPattern)
    if ($entries.Count -ne 1) {
        throw (New-NotesError 'Notas oficiais incompatíveis.' $found 'Inclua uma única entrada desta versão no changelog.')
    }
    $found = $entries[0].Groups['title'].Value
    Assert-BilingualEditorialBody $entries[0].Groups['body'].Value '###'
} else {
    $english = [regex]::Match($notes, '(?m)^## English[ \t]*\r?$')
    $portuguese = [regex]::Match($notes, '(?m)^## (?:Português|Portuguese)[ \t]*\r?$')
    if ($english.Success -and $portuguese.Success -and $english.Index -gt $portuguese.Index) {
        throw (New-NotesError 'Notas oficiais incompatíveis.' $found 'A seção ## English deve preceder a seção em português.')
    }
}

Write-Output $notes
