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

    $valid = "# WinCore Manager v$version`n`n## English`n`nRelease fixture.`n`n## Português`n`nFixture de release.`n"
    $validCommit = New-NotesCommit $valid
    $actual = Read-Notes $validCommit
    if ($actual -cne $valid) { throw 'The approved notes were not returned byte-for-byte.' }
    Write-Host 'PASS valid English-first notes'

    # The working tree copy must not be used when the approved commit has valid notes.
    Set-NotesFile "# WinCore Manager $version`n`nInvalid working tree copy.`n"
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

    $bomContent = "# WinCore Manager v$version`n`n## English`n`nBOM fixture.`n"
    $bomCommit = New-NotesCommit $bomContent 'bom' -Bom
    $actual = Read-Notes $bomCommit
    if ($actual -cne $bomContent) { throw 'A UTF-8 BOM was not accepted or was left in the returned notes.' }
    Write-Host 'PASS UTF-8 BOM is accepted and removed from the returned notes'

    $crlfContent = "# WinCore Manager v$version`r`n`r`n## English`r`n`r`nCRLF fixture.`r`n"
    $crlfCommit = New-NotesCommit $crlfContent 'crlf'
    $actual = Read-Notes $crlfCommit
    if ($actual -cne $crlfContent) { throw 'CRLF notes were not preserved.' }
    Write-Host 'PASS CRLF notes are accepted and preserved'

    $portugueseFirst = "# WinCore Manager v$version`n`n## Português`n`nFixture.`n`n## English`n`nFixture.`n"
    $orderCommit = New-NotesCommit $portugueseFirst 'portuguese first'
    Assert-Refused 'Portuguese before English' $orderCommit @(
        'Notas oficiais incompatíveis', 'English deve preceder'
    )
}
finally {
    $item = Get-Item -LiteralPath $root
    if ($item.Parent.FullName -ieq ([IO.Path]::GetTempPath()).TrimEnd('\') -and
        $item.Name -cmatch '^wincore-notes-[a-f0-9]{32}$' -and !($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
