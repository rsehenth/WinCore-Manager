#Requires -Version 5.1
<# Exercises the official release notes gate against disposable Git repositories and commits. #>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = (New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) "wincore-notes-$([guid]::NewGuid().ToString('N'))")).FullName
$notesGate = Join-Path $PSScriptRoot 'Get-ReleaseNotes.ps1'
$repo = Join-Path $root 'repository'
$version = '9.0.0-rc.24'
$relativeNotes = "docs/releases/v$version.md"

function Invoke-FixtureGit {
    $value = & git.exe @args
    if ($LASTEXITCODE -ne 0) { throw "Synthetic Git command failed: $($args -join ' ')" }
    $value
}

function Set-NotesFile([string] $Content, [switch] $Bom) {
    $path = Join-Path $repo $relativeNotes
    $null = New-Item -ItemType Directory -Path (Split-Path -Parent $path) -Force
    [IO.File]::WriteAllText($path, $Content, [Text.UTF8Encoding]::new([bool]$Bom))
}

function New-NotesCommit([string] $Content, [string] $Message = 'notes', [switch] $Bom) {
    Set-NotesFile $Content -Bom:$Bom
    $null = Invoke-FixtureGit -C $repo add -- $relativeNotes
    $null = Invoke-FixtureGit -C $repo -c user.name=Fixture -c user.email=fixture@example.invalid -c commit.gpgsign=false commit --quiet -m $Message
    $commit = Invoke-FixtureGit -C $repo rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or $commit -cnotmatch '^[0-9a-f]{40}$') { throw 'Could not resolve the fixture commit.' }
    return $commit
}

function Read-Notes([string] $Commit, [string] $ExpectedVersion = $version) {
    & $notesGate -RepositoryDirectory $repo -Version $ExpectedVersion -Commit $Commit
}

function Assert-Refused([string] $Name, [string] $Commit, [string[]] $Patterns, [string] $ExpectedVersion = $version) {
    $failed = $false
    $message = ''
    try { $null = Read-Notes $Commit $ExpectedVersion }
    catch { $failed = $true; $message = $_.Exception.Message }
    if (!$failed) { throw "Expected refusal: $Name" }
    foreach ($pattern in $Patterns) {
        if ($message -notmatch $pattern) { throw "Expected '$pattern' in refusal '$Name'. Actual: $message" }
    }
    Write-Host "PASS $Name"
}

try {
    $null = Invoke-FixtureGit init --quiet $repo
    $null = Invoke-FixtureGit -C $repo config --local core.autocrlf false
    $null = Invoke-FixtureGit -C $repo config --local core.hooksPath (Join-Path $root 'no-hooks')
    $null = New-Item -ItemType Directory -Path (Join-Path $repo 'docs/releases') -Force

    $english = '## English (EN-US)'
    $portuguese = '## Português Brasil (PT-BR)'
    $englishBody = "$english`n`n### What's New`n`n- Adds a startup update prompt.`n`n### Bug Fixes`n`n- Keeps the dashboard available after a failed update.`n`n### Downloads`n`n- <https://example.invalid/setup.exe>"
    $portugueseBody = "$portuguese`n`n### Novidades`n`n- Adiciona um aviso de atualização na inicialização.`n`n### Correções`n`n- Mantém o painel disponível após uma falha de atualização.`n`n### Downloads`n`n- <https://example.invalid/setup.exe>"
    $valid = "# WinCore Manager v$version`n`n$englishBody`n`n$portugueseBody`n"
    $bilingualChangelog = ($englishBody + "`n`n" + $portugueseBody) -replace '(?m)^##', '###'
    $legacyChangelog = "## 1.1.0 - Stable`n`n### Español`n`n- Historical entry.`n"
    $validChangelog = "# Changelog`n`n## $version - Pre-release`n`n$bilingualChangelog`n`n$legacyChangelog"
    $changelogPath = Join-Path $repo 'CHANGELOG.md'
    [IO.File]::WriteAllText($changelogPath, $validChangelog)
    $null = Invoke-FixtureGit -C $repo add -- CHANGELOG.md
    $validCommit = New-NotesCommit $valid
    $actual = Read-Notes $validCommit
    if ($actual -cne $valid) { throw 'The approved notes were not returned byte-for-byte.' }
    Write-Host 'PASS bilingual notes and current changelog with optional sections omitted and historical entry preserved'

    # The working tree copy must not be used when the approved commit has valid notes.
    Set-NotesFile "# WinCore Manager $version`n`nInvalid working tree copy.`n"
    [IO.File]::WriteAllText($changelogPath, 'Invalid working tree changelog.')
    $actual = Read-Notes $validCommit
    if ($actual -cne $valid) { throw 'The notes script read the working tree instead of the approved blob.' }
    Write-Host 'PASS approved blob wins over the working tree'

    $wrongTitle = "# WinCore Manager $version`n`n## English`n`nFixture.`n"
    $wrongCommit = New-NotesCommit $wrongTitle 'wrong title'
    Assert-Refused 'title without the v prefix' $wrongCommit @(
        'Notas oficiais incompatíveis', [regex]::Escape($relativeNotes),
        [regex]::Escape("# WinCore Manager $version"), [regex]::Escape("# WinCore Manager v$version"),
        [regex]::Escape($wrongCommit), 'Corrija as notas'
    )

    $null = Invoke-FixtureGit -C $repo rm --quiet -- $relativeNotes
    $null = Invoke-FixtureGit -C $repo -c user.name=Fixture -c user.email=fixture@example.invalid -c commit.gpgsign=false commit --quiet -m 'missing notes'
    $missingCommit = Invoke-FixtureGit -C $repo rev-parse HEAD
    Assert-Refused 'missing notes file' $missingCommit @(
        'Notas oficiais ausentes', [regex]::Escape($relativeNotes), [regex]::Escape($missingCommit), 'Corrija as notas'
    )

    $emptyCommit = New-NotesCommit "# WinCore Manager v$version`n" 'empty body'
    Assert-Refused 'empty notes body' $emptyCommit @(
        'Notas oficiais incompatíveis', 'não vazio', [regex]::Escape($relativeNotes)
    )

    $otherVersionCommit = New-NotesCommit "# WinCore Manager v9.0.0-rc.23`n`nOther version.`n" 'other version'
    Assert-Refused 'notes for another version' $otherVersionCommit @(
        'Notas oficiais incompatíveis', [regex]::Escape("# WinCore Manager v$version")
    )

    # A binary blob with invalid UTF-8 must be refused by strict decoding.
    Set-NotesFile 'placeholder'
    [IO.File]::WriteAllBytes((Join-Path $repo $relativeNotes), [byte[]](0x23, 0x20, 0xC3, 0x28, 0x0A, 0x62, 0x6F, 0x64, 0x79, 0x0A))
    $null = Invoke-FixtureGit -C $repo add -- $relativeNotes
    $null = Invoke-FixtureGit -C $repo -c user.name=Fixture -c user.email=fixture@example.invalid -c commit.gpgsign=false commit --quiet -m 'invalid utf8'
    $invalidUtf8Commit = Invoke-FixtureGit -C $repo rev-parse HEAD
    Assert-Refused 'invalid UTF-8' $invalidUtf8Commit @('codificação inválida', 'UTF-8')

    $bomContent = $valid.Replace("Adds a startup update prompt.", "Adds a startup update notice.")
    $bomCommit = New-NotesCommit $bomContent 'bom' -Bom
    $actual = Read-Notes $bomCommit
    if ($actual -cne $bomContent) { throw 'A UTF-8 BOM was not accepted or was left in the returned notes.' }
    Write-Host 'PASS UTF-8 BOM is accepted and removed from the returned notes'

    $crlfContent = $valid.Replace("`n", "`r`n")
    $crlfCommit = New-NotesCommit $crlfContent 'crlf'
    $actual = Read-Notes $crlfCommit
    if ($actual -cne $crlfContent) { throw 'CRLF notes were not preserved.' }
    Write-Host 'PASS CRLF notes are accepted and preserved'

    $invalidBodies = [ordered]@{
        'former English-only format' = "## Improvements`n- Fixture."
        'missing Portuguese block' = $englishBody
        'missing English block' = $portugueseBody
        'Portuguese before English' = "$portugueseBody`n`n$englishBody"
        'duplicate English block' = "$englishBody`n`n$englishBody`n`n$portugueseBody"
        'unexpected Spanish language block' = "$englishBody`n`n$portugueseBody`n`n## Español`n- Notas de la versión."
        'category name in the wrong language' = $englishBody.Replace("### What's New", '### Novidades') + "`n`n$portugueseBody"
        'appended HTML heading' = "$englishBody`n`n$portugueseBody`n<h2>Español</h2>`n- Notas de la versión."
        'prohibited limitations section' = "$englishBody`n`n$portugueseBody`n`n### Limitações`n- Fixture."
        'case-sensitive category heading' = $englishBody.Replace('### Bug Fixes', '### bug fixes') + "`n`n$portugueseBody"
        'duplicate category' = "$englishBody`n`n### Downloads`n- Second download.`n`n$portugueseBody"
        'incorrect category order' = "$english`n### Security`n- First.`n### Improvements`n- Second.`n`n$portugueseBody"
        'empty category' = "$english`n### What's New`n`n### Bug Fixes`n- Fixture.`n`n$portugueseBody"
        'empty category at end' = "$englishBody`n`n$portuguese`n### Downloads`n-"
        'missing matching translated category' = "$englishBody`n`n$portuguese`n### Downloads`n- Tradução."
        'template instructions' = "$englishBody`n`n<!-- Write in EN-US. -->`n`n$portugueseBody"
        'template placeholder' = "$english`n### Improvements`n- <User-facing improvement.>`n`n$portugueseBody"
        'unsectioned notes' = '- Fixture.'
    }
    foreach ($name in $invalidBodies.Keys) {
        $invalidCommit = New-NotesCommit "# WinCore Manager v$version`n`n$($invalidBodies[$name])`n" $name
        Assert-Refused $name $invalidCommit @('Notas oficiais incompatíveis', [regex]::Escape($relativeNotes))
    }

    $utf16 = "# WinCore Manager v$version`n`n## Improvements`n- UTF-16 fixture."
    [IO.File]::WriteAllText((Join-Path $repo $relativeNotes), $utf16, [Text.Encoding]::Unicode)
    $null = Invoke-FixtureGit -C $repo add -- $relativeNotes
    $null = Invoke-FixtureGit -C $repo -c user.name=Fixture -c user.email=fixture@example.invalid -c commit.gpgsign=false commit --quiet -m 'utf16'
    $utf16Commit = Invoke-FixtureGit -C $repo rev-parse HEAD
    Assert-Refused 'UTF-16 with BOM' $utf16Commit @('codificação inválida', 'UTF-8')

    $invalidChangelogs = [ordered]@{
        'missing changelog entry' = "# Changelog`n`n$legacyChangelog"
        'duplicate changelog entry' = "$validChangelog`n## $version - Pre-release`n`n$bilingualChangelog"
        'changelog with English only' = "## $version - Pre-release`n`n" + ($englishBody -replace '(?m)^##', '###')
        'changelog with Spanish block' = $validChangelog.Replace($legacyChangelog, "### Español`n- Tercer idioma.`n`n$legacyChangelog")
        'changelog with incorrect heading levels' = $validChangelog.Replace($bilingualChangelog, "$englishBody`n`n$portugueseBody")
    }
    foreach ($name in $invalidChangelogs.Keys) {
        [IO.File]::WriteAllText($changelogPath, $invalidChangelogs[$name])
        $null = Invoke-FixtureGit -C $repo add -- CHANGELOG.md
        $invalidCommit = New-NotesCommit $valid $name
        Assert-Refused $name $invalidCommit @('Notas oficiais incompatíveis', 'CHANGELOG.md')
    }

    $null = Invoke-FixtureGit -C $repo rm --quiet -- CHANGELOG.md
    $noChangelog = New-NotesCommit $valid 'missing changelog file'
    Assert-Refused 'missing changelog file' $noChangelog @('Notas oficiais ausentes', 'CHANGELOG.md')

    $legacy = '1.1.0'
    $relativeNotes = "docs/releases/v$legacy.md"
    $legacyNotes = "# WinCore Manager v$legacy`n`n## English`n- Fixture.`n## Português`n- Fixture."
    $legacyCommit = New-NotesCommit $legacyNotes 'historical notes'
    if ((Read-Notes $legacyCommit $legacy) -cne $legacyNotes) { throw 'Historical notes were rejected or changed.' }
    Write-Host 'PASS historical English-first notes'
    $portugueseFirst = "# WinCore Manager v$legacy`n`n## Português`n- Fixture.`n## English`n- Fixture."
    $orderCommit = New-NotesCommit $portugueseFirst 'historical Portuguese first'
    Assert-Refused 'historical Portuguese before English' $orderCommit @('English deve preceder') $legacy
}
finally {
    $item = Get-Item -LiteralPath $root
    if ($item.Parent.FullName -ieq ([IO.Path]::GetTempPath()).TrimEnd('\') -and
        $item.Name -cmatch '^wincore-notes-[a-f0-9]{32}$' -and !($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
