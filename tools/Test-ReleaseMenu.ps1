#Requires -Version 5.1
<# Exercises the official menu and the real publisher with disposable inputs and synthetic external calls. #>
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression.FileSystem

$source = Split-Path -Parent $PSScriptRoot
$temp = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path.TrimEnd('\')
$root = (New-Item -ItemType Directory -Path (Join-Path $temp ('wincore-menu-' + [guid]::NewGuid().ToString('N')))).FullName
$originalEnvironment = @{}
foreach ($name in @('PATH', 'TMP', 'TEMP', 'ProgramFiles(x86)', 'WINCORE_MENU_TEST_VS', 'WINCORE_MENU_TEST_SDK', 'WINCORE_P256_PRIVATE_KEY_FILE')) {
    $originalEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
}

function Assert-Condition([bool] $Ok, [string] $Message) {
    if (!$Ok) { throw $Message }
}

function Read-Host([string] $Prompt, [switch] $AsSecureString) {
    $state.Prompts.Add($Prompt)
    if ($state.Inputs.Count -eq 0) { throw 'Unexpected prompt after scenario inputs were exhausted.' }
    $next = $state.Inputs.Dequeue()
    if ($next -is [scriptblock]) { $next = & $next }
    if ($AsSecureString) {
        $state.PrivatePrompts++
        return (ConvertTo-SecureString -String $next -AsPlainText -Force)
    }
    return $next
}

function gh {
    $global:LASTEXITCODE = 0
    if ($args[0] -ceq 'api') {
        $releases = 'repos/rsehenth/WinCore-Manager/releases'
        if ($args -ccontains "$releases/101/assets?per_page=100") {
            return '[[' + (($state.RemoteAssets | ForEach-Object { ConvertTo-Json -InputObject $_ -Compress }) -join ',') + ']]'
        }
        if ($args -ccontains "$releases/101" -and $args -ccontains 'PATCH') {
            Assert-Condition ($args -ccontains 'draft=false') 'Expected promotion of the checked draft ID.'
            $state.Uploads.Add('promote-draft')
            return
        }
        Assert-Condition ($args -ccontains "${releases}?per_page=100") 'Unexpected GitHub API request.'
        if ($args -ccontains '--jq') { return $state.Published }
        if ($state.ReadTimeouts -gt 0) {
            $state.ReadTimeouts--
            $global:LASTEXITCODE = 1
            return 'gh: Service Unavailable (HTTP 503)'
        }
        if ($state.Draft) { return '[[{"id":101,"draft":true,"tag_name":"v' + $fixtureVersion + '"}]]' }
        return '[[]]'
    }
    Assert-Condition ($args[0] -ceq 'release' -and $args -ccontains '--verify-tag') 'Unexpected GitHub release command.'
    Assert-Condition (!$env:WINCORE_P256_PRIVATE_KEY_FILE) 'Custody path leaked into publisher.'
    if ($args[1] -ceq 'create') {
        Assert-Condition ($args -ccontains '--draft') 'First GitHub operation must create a draft.'
        $notesIndex = [Array]::IndexOf($args, '--notes-file')
        Assert-Condition ($notesIndex -ge 0 -and $notesIndex -lt ($args.Count - 1) -and
            $args -cnotcontains '--generate-notes') 'Draft must use official notes without automatic fallback.'
        $uploadedNotes = $args[$notesIndex + 1]
        Assert-Condition ([IO.File]::ReadAllText($uploadedNotes) -ceq $validNotes) 'Uploaded notes differ from the approved UTF-8 Git blob.'
        $state.NoteFiles.Add($uploadedNotes)
        $state.Uploads.Add('create-draft')
        $state.Draft = $true
        $state.RemoteAssets = @(foreach ($asset in $args) {
            if ($asset -cnotmatch '(?:\.zip|\.exe|\.sig|\.txt)$' -or !(Test-Path -LiteralPath $asset -PathType Leaf)) { continue }
            $file = Get-Item -LiteralPath $asset
            $hash = (Get-FileHash -LiteralPath $asset).Hash.ToLowerInvariant()
            [pscustomobject] @{ name = $file.Name; state = 'uploaded'; digest = "sha256:$hash"; size = $file.Length }
        })
        if ($state.CorruptUpload) { $state.RemoteAssets[0].digest = 'sha256:wrong' }
        if ($state.ChangeTagAfterDraft) { $state.TagAvailable = $false }
    } else { throw 'Unexpected GitHub release operation.' }
}

function Get-ItemProperty {
    param([string] $LiteralPath, [string] $Name)
    if ($Name -cne 'KitsRoot10') { throw 'Unexpected registry query.' }
    return [pscustomobject] @{ KitsRoot10 = $kits }
}

function Start-Process {
    param([string] $FilePath, [string] $WorkingDirectory, [string] $ArgumentList, [string] $WindowStyle, [switch] $PassThru)
    Assert-Condition ($PassThru -and $WindowStyle -eq 'Hidden') 'Unexpected smoke invocation.'
    Assert-Condition (Test-Path -LiteralPath $FilePath -PathType Leaf) 'Smoke image was not extracted.'
    Assert-Condition (!$env:WINCORE_P256_PRIVATE_KEY_FILE) 'Custody path leaked into smoke.'
    $state.Smokes.Add($ArgumentList)
    $exitCode = if ($state.FailRecovery -and $ArgumentList -ceq '"--quiet"') { 6 } else { 0 }
    $fake = [pscustomobject] @{ Handle = 1; ExitCode = $exitCode }
    $fake | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value { param($Timeout) return ($Timeout -eq 30000) }
    $fake | Add-Member -MemberType ScriptMethod -Name Dispose -Value {}
    return $fake
}

function New-FixtureAssets([string] $Directory) {
    $layout = Join-Path $root ('layout-' + [guid]::NewGuid().ToString('N'))
    $app = Join-Path $layout 'WinCoreManager'
    $recovery = Join-Path $app 'Recovery'
    $null = New-Item -ItemType Directory -Path $recovery
    [IO.File]::WriteAllText((Join-Path $app 'WinCoreManager.exe'), 'fixture, never executed')
    [IO.File]::WriteAllText((Join-Path $recovery 'WinCoreManager.Recover.exe'), 'fixture, never executed')
    $zip = Join-Path $Directory "WinCoreManager-$fixtureVersion-win-x64-portable.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory($layout, $zip)
    [IO.File]::WriteAllText("$zip.sig", 'fixture, no signature')
    [IO.File]::WriteAllText((Join-Path $Directory "WinCoreManager-$fixtureVersion-source.zip"), 'fixture')
    foreach ($suffix in 'setup.exe', 'setup.exe.sig', 'distribution.txt', 'distribution.txt.sig') {
        [IO.File]::WriteAllText((Join-Path $Directory "WinCoreManager-$fixtureVersion-win-x64-$suffix"), 'fixture')
    }
    [IO.File]::WriteAllText((Join-Path $Directory 'SHA256SUMS.txt'), 'fixture')
}

function New-NotesFixtureCommit([string] $Path, [string] $Content) {
    [IO.File]::WriteAllText((Join-Path $fixtureCheckout $Path), $Content, [Text.UTF8Encoding]::new($false))
    git.exe -C $fixtureCheckout add -- $Path
    Assert-Condition ($LASTEXITCODE -eq 0) 'Could not stage fixture release notes.'
    git.exe -C $fixtureCheckout -c user.name=Fixture -c user.email=fixture@example.invalid -c commit.gpgsign=false commit --quiet -m 'Fixture release notes'
    Assert-Condition ($LASTEXITCODE -eq 0) 'Could not commit fixture release notes.'
    $head = git.exe -C $fixtureCheckout rev-parse HEAD
    Assert-Condition ($LASTEXITCODE -eq 0) 'Could not resolve the fixture commit.'
    return $head
}

function Invoke-Scenario([object[]] $Inputs, [string] $Expected) {
    $state.Inputs.Clear()
    $state.Prompts.Clear()
    foreach ($inputValue in $Inputs) { $state.Inputs.Enqueue($inputValue) }
    $pathBefore = $env:PATH
    $output = (& (Join-Path $fixtureCheckout 'Release-WinCore.ps1') 6>&1) -join [Environment]::NewLine
    Assert-Condition ($state.Inputs.Count -eq 0) 'The menu did not consume every scenario input.'
    Assert-Condition ($output.Contains($Expected)) "Expected '$Expected' in menu output. Actual output: $output"
    Assert-Condition (!$output.Contains($custodyMarker)) 'The fixture custody path was printed.'
    Assert-Condition ($env:WINCORE_P256_PRIVATE_KEY_FILE -ceq 'inherited-test-marker') 'The inherited environment was not restored.'
    Assert-Condition ($env:PATH -ceq $pathBefore) 'PATH was not restored.'
    return $output
}

try {
    $fixtureVersion = '9.0.0-rc.16'
    $fixtureSdk = '77.1.2'
    $state = @{
        Inputs = [Collections.Generic.Queue[object]]::new()
        Prompts = [Collections.Generic.List[string]]::new()
        Uploads = [Collections.Generic.List[string]]::new()
        Smokes = [Collections.Generic.List[string]]::new()
        NoteFiles = [Collections.Generic.List[string]]::new()
        PrivatePrompts = 0; Builds = 0; Checks = 0; GateError = ''; Published = 'v1.0.0-rc.14'
        FailBuild = $false; FailRecovery = $false; TagAvailable = $true; ChangeTagAfterDraft = $false
        Draft = $false; RemoteAssets = @(); CorruptUpload = $false; ReadTimeouts = 0
        CheckoutStatus = 'Current'; CheckoutError = ''; FastForwardError = ''; CheckoutCalls = 0; RestartRequired = $false
    }
    $fixtureCheckout = Join-Path $root 'checkout fixture'
    $tools = (New-Item -ItemType Directory -Path (Join-Path $fixtureCheckout 'tools')).FullName
    $bin = (New-Item -ItemType Directory -Path (Join-Path $root 'bin')).FullName
    $programFiles = (New-Item -ItemType Directory -Path (Join-Path $root 'program files')).FullName
    $vsInstaller = (New-Item -ItemType Directory -Path (Join-Path $programFiles 'Microsoft Visual Studio\Installer')).FullName
    $visualStudio = Join-Path $root 'visual studio'
    $linker = (New-Item -ItemType Directory -Path (Join-Path $visualStudio 'VC\Tools\MSVC\10.0\bin\Hostx64\x64')).FullName
    $sdkLib = Join-Path $root 'windows-sdk\Lib\10.0.1.0'
    $kits = Join-Path $root 'windows-sdk'
    $kernel = (New-Item -ItemType Directory -Path (Join-Path $sdkLib 'um\x64')).FullName
    $ucrt = (New-Item -ItemType Directory -Path (Join-Path $sdkLib 'ucrt\x64')).FullName
    foreach ($file in @((Join-Path $kernel 'kernel32.lib'), (Join-Path $ucrt 'ucrt.lib'), (Join-Path $linker 'link.exe'))) {
        [IO.File]::WriteAllText($file, 'fixture')
    }
    Copy-Item -LiteralPath (Join-Path $source 'Release-WinCore.ps1') -Destination $fixtureCheckout
    Copy-Item -LiteralPath (Join-Path $source 'tools\Publish-GitHubRelease.ps1') -Destination $tools
    Set-Content -LiteralPath (Join-Path $tools 'Test-WinCoreInstallerParity.ps1') -Encoding UTF8 -Value @'
param($PortableZip, $Installer, $Version)
Assert-Condition ($Version -ceq $fixtureVersion -and (Test-Path -LiteralPath $PortableZip) -and
    (Test-Path -LiteralPath $Installer)) 'Wrong installer parity inputs.'
'@
    Copy-Item -LiteralPath (Join-Path $source 'tools\Get-ReleaseNotes.ps1') -Destination $tools
    Set-Content -LiteralPath (Join-Path $fixtureCheckout 'global.json') -Value ('{"sdk":{"version":"' + $fixtureSdk + '"}}')
    $props = Join-Path $fixtureCheckout 'Directory.Build.props'
    $propsTemplate = '<Project><PropertyGroup><Version>{0}</Version><WinCoreRuntimeVersion>10.0.16</WinCoreRuntimeVersion></PropertyGroup></Project>'
    Set-Content -LiteralPath $props -Value ($propsTemplate -f $fixtureVersion)
    git.exe -C $fixtureCheckout init --quiet
    Assert-Condition ($LASTEXITCODE -eq 0) 'Could not initialize the fixture repository.'
    git.exe -C $fixtureCheckout config --local core.autocrlf false
    Assert-Condition ($LASTEXITCODE -eq 0) 'Could not set fixture line-ending behavior.'
    git.exe -C $fixtureCheckout config --local core.hooksPath (Join-Path $root 'no-hooks')
    Assert-Condition ($LASTEXITCODE -eq 0) 'Could not isolate fixture hooks.'
    $null = New-Item -ItemType Directory -Path (Join-Path $fixtureCheckout 'docs/releases')
    $relativeNotes = "docs/releases/v$fixtureVersion.md"
    $body = "## English (EN-US)`n`n### Bug Fixes`n`n- Completes recovery after an interrupted update.`n`n## Português Brasil (PT-BR)`n`n### Correções`n`n- Conclui a recuperação após uma atualização interrompida."
    $validNotes = "# WinCore Manager v$fixtureVersion`n`n$body"
    $changelogBody = $body -replace '(?m)^##', '###'
    [IO.File]::WriteAllText((Join-Path $fixtureCheckout 'CHANGELOG.md'), "# Changelog`n`n## $fixtureVersion - Pre-release`n`n$changelogBody")
    git.exe -C $fixtureCheckout add -- CHANGELOG.md
    Assert-Condition ($LASTEXITCODE -eq 0) 'Could not stage the bilingual changelog fixture.'
    $shaWithoutNotes = New-NotesFixtureCommit 'docs/releases/v9.0.0-rc.15.md' ("# WinCore Manager v9.0.0-rc.15" + [char]10 + 'Fixture')
    $shaWithWrongNotes = New-NotesFixtureCommit $relativeNotes ("# WinCore Manager v9.0.0-rc.15" + [char]10 + 'Fixture')
    $shaWithEmptyNotes = New-NotesFixtureCommit $relativeNotes "# WinCore Manager v$fixtureVersion"
    $fixtureSha = New-NotesFixtureCommit $relativeNotes $validNotes
    [IO.File]::WriteAllText((Join-Path $fixtureCheckout $relativeNotes), 'Working tree notes are not the approved notes.')

    $nativeFixture = @'
using System;
using System.IO;
using System.Reflection;
public static class ReleaseMenuFixture
{
    public static int Main(string[] args)
    {
        switch (Path.GetFileName(Assembly.GetEntryAssembly().Location))
        {
            case "dotnet.exe":
                if (args.Length == 1 && args[0] == "--version") Console.WriteLine(Environment.GetEnvironmentVariable("WINCORE_MENU_TEST_SDK"));
                else if (args.Length == 3 && args[0] == "--list-runtimes" && args[1] == "--arch" && args[2] == "x64")
                    Console.WriteLine("Microsoft.NETCore.App 10.0.16 [fixture]");
                else return 1;
                return 0;
            case "vswhere.exe":
                Console.WriteLine(Environment.GetEnvironmentVariable("WINCORE_MENU_TEST_VS"));
                return 0;
            default:
                return args.Length == 4 && args[0] == "verify" &&
                    Environment.GetEnvironmentVariable("WINCORE_P256_PRIVATE_KEY_FILE") == null ? 2 : 1;
        }
    }
}
'@
    $fakeDotnet = Join-Path $bin 'dotnet.exe'
    Add-Type -TypeDefinition $nativeFixture -OutputAssembly $fakeDotnet -OutputType ConsoleApplication
    $signer = Join-Path $bin 'fixture-signer.exe'
    Copy-Item -LiteralPath $fakeDotnet -Destination $signer
    Copy-Item -LiteralPath $fakeDotnet -Destination (Join-Path $vsInstaller 'vswhere.exe')
    $env:PATH = "$bin;$env:PATH"
    $env:TMP = $root
    $env:TEMP = $root
    [Environment]::SetEnvironmentVariable('ProgramFiles(x86)', $programFiles, 'Process')
    $env:WINCORE_MENU_TEST_VS = $visualStudio
    $env:WINCORE_MENU_TEST_SDK = $fixtureSdk
    $env:WINCORE_P256_PRIVATE_KEY_FILE = 'inherited-test-marker'
    $publicKey = Join-Path $root 'public.b64'
    $custodyMarker = Join-Path $root 'fixture-custody-path.txt'
    [IO.File]::WriteAllText($custodyMarker, 'placeholder, no key')
    # Canonical DER structure only. The fixture executables never perform cryptography.
    $hex = '3059301306072A8648CE3D020106082A8648CE3D03010703420004' + ('01' * 64)
    $der = [byte[]] $(for ($offset = 0; $offset -lt $hex.Length; $offset += 2) {
        [Convert]::ToByte($hex.Substring($offset, 2), 16)
    })
    $rawPath = Join-Path $root 'public.der'
    [IO.File]::WriteAllBytes($rawPath, $der)
    [IO.File]::WriteAllText($publicKey, [Convert]::ToBase64String($der))
    $pin = (Get-FileHash -LiteralPath $rawPath -Algorithm SHA256).Hash

    Set-Content -LiteralPath (Join-Path $tools 'Assert-ReleaseGate.ps1') -Value @'
param([string] $Commit, [switch] $LegacyUnsigned)
if ($state.GateError) { throw $state.GateError }
Assert-Condition (!$env:WINCORE_P256_PRIVATE_KEY_FILE) 'The gate saw the custody path.'
Assert-Condition (!$LegacyUnsigned -and (!$Commit -or $Commit -ceq $fixtureSha)) 'Incorrect release gate identity.'
return $fixtureSha
'@
    Set-Content -LiteralPath (Join-Path $tools 'Assert-ReleaseCheckout.ps1') -Value @'
param([string] $RepositoryDirectory, [string] $Remote, [string] $Branch = 'main', [switch] $FastForward)
$state.CheckoutCalls++
Assert-Condition ($RepositoryDirectory -ceq $fixtureCheckout) 'Wrong checkout preflight directory.'
Assert-Condition ($Remote -ceq 'https://github.com/rsehenth/WinCore-Manager.git') 'Wrong checkout preflight remote.'
Assert-Condition ($Branch -ceq 'main') 'Wrong checkout preflight branch.'
if ($state.CheckoutError) { throw $state.CheckoutError }
$old = 'a' * 40
if ($FastForward) {
    Assert-Condition ($state.CheckoutStatus -ceq 'Stale') 'Fast-forward without a stale checkout.'
    if ($state.FastForwardError) { throw $state.FastForwardError }
    return [pscustomobject]@{
        Status = 'Updated'; Branch = 'main'; PreviousHead = $old; Head = $fixtureSha; RemoteCommit = $fixtureSha
        Updated = $true; RestartRequired = $state.RestartRequired; ChangedScripts = @()
    }
}
if ($state.CheckoutStatus -ceq 'Stale') {
    return [pscustomobject]@{
        Status = 'Stale'; Branch = 'main'; PreviousHead = $old; Head = $old; RemoteCommit = $fixtureSha
        Updated = $false; RestartRequired = $false; ChangedScripts = @()
    }
}
return [pscustomobject]@{
    Status = 'Current'; Branch = 'main'; PreviousHead = $fixtureSha; Head = $fixtureSha; RemoteCommit = $fixtureSha
    Updated = $false; RestartRequired = $false; ChangedScripts = @()
}
'@
    Set-Content -LiteralPath (Join-Path $tools 'Assert-ReleaseTag.ps1') -Value @'
param($RepositoryDirectory, $Remote, $Tag, $Commit)
Assert-Condition ($RepositoryDirectory -ceq $fixtureCheckout -and $Remote -ceq 'https://github.com/rsehenth/WinCore-Manager.git') 'Wrong official tag repository.'
Assert-Condition ($Tag -ceq "v$fixtureVersion" -and $Commit -ceq $fixtureSha) 'Wrong tag identity.'
if (!$state.TagAvailable) { throw 'Fixture tag rejected.' }
'@
    Set-Content -LiteralPath (Join-Path $tools 'New-PortableRelease.ps1') -Value @'
param($ReleaseDirectory, [switch] $PublishedBuild, $Commit, $PortablePublicKeyFile, $PortableSigner, $ApprovedSpkiSha256, $Dotnet)
$state.Builds++
Assert-Condition ($PublishedBuild -and $Commit -ceq $fixtureSha -and $Dotnet -ceq $fakeDotnet) 'Incorrect signed build delegation.'
Assert-Condition ($PortablePublicKeyFile -ceq $publicKey -and $ApprovedSpkiSha256 -ceq $pin -and $PortableSigner -ceq $signer) 'Incorrect signing inputs.'
Assert-Condition ($env:WINCORE_P256_PRIVATE_KEY_FILE -ceq $custodyMarker) 'The custody path was not passed to the packager.'
$env:PATH = 'fixture-modified-path'
if ($state.FailBuild) {
    [IO.File]::WriteAllText((Join-Path $ReleaseDirectory 'evidence.txt'), 'preserve')
    throw "Fixture build failed: $env:WINCORE_P256_PRIVATE_KEY_FILE"
}
New-FixtureAssets $ReleaseDirectory
'@
    Set-Content -LiteralPath (Join-Path $tools 'Test-ReleaseChecksums.ps1') -Value @'
param($ReleaseDirectory, $Mode, $Version, $ExpectedCommit, $PortablePublicKeyFile, $ApprovedSpkiSha256, $Dotnet, [switch] $RequireDual)
$state.Checks++
Assert-Condition (!$env:WINCORE_P256_PRIVATE_KEY_FILE) 'The verifier saw the custody path.'
Assert-Condition ($Mode -ceq 'SignedPublished' -and $Version -ceq $fixtureVersion -and $ExpectedCommit -ceq $fixtureSha) 'Wrong verification identity.'
Assert-Condition ($PortablePublicKeyFile -ceq $publicKey -and $ApprovedSpkiSha256 -ceq $pin) 'Wrong verification pin.'
Assert-Condition ($RequireDual -and @(Get-ChildItem -LiteralPath $ReleaseDirectory -File).Count -eq 8) 'Expected eight fixture assets.'
return $fixtureSha
'@

    $null = Invoke-Scenario @('9', '2', '3') 'Valide os artefatos'
    Write-Host 'PASS invalid option, disabled publication and exit'

    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    try {
        $principal = [Security.Principal.WindowsPrincipal]::new($identity)
        $runnerElevated = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    } finally { $identity.Dispose() }
    $state.GateError = 'Fixture reached the CI gate using a standard token.'
    $elevatedMessage = 'Abra o menu sem elevação para executar o smoke do recuperador.'
    $expected = if ($runnerElevated) { $elevatedMessage } else { $state.GateError }
    $null = Invoke-Scenario @('1', '3') $expected
    $state.GateError = ''
    Write-Host "PASS actual Windows token policy (runner elevated: $runnerElevated)"

    $auditBlocker = Join-Path $tools 'fixture-block-audit'
    Set-Content -LiteralPath (Join-Path $tools 'distribution_runtime.py') -Encoding ASCII -Value @'
from pathlib import Path
import sys

if len(sys.argv) != 5 or sys.argv[1] != "check":
    raise SystemExit(2)
if Path(__file__).with_name("fixture-block-audit").exists():
    raise SystemExit(3)
Path(sys.argv[4]).write_text("{}", encoding="utf-8")
'@

    # Model both Windows token types in the disposable copy used by the synthetic scenarios.
    $fixtureMenu = Join-Path $fixtureCheckout 'Release-WinCore.ps1'
    $menuText = [IO.File]::ReadAllText($fixtureMenu)
    $roleLookup = '$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)'
    Assert-Condition (([regex]::Matches($menuText, [regex]::Escape($roleLookup))).Count -eq 1) 'Expected one Windows role lookup in the fixture menu.'
    [IO.File]::WriteAllText($fixtureMenu, $menuText.Replace($roleLookup, '$state.ElevatedFixture'), [Text.UTF8Encoding]::new($true))
    $state.ElevatedFixture = $true
    $null = Invoke-Scenario @('1', '3') $elevatedMessage
    $state.ElevatedFixture = $false
    Write-Host 'PASS elevated fixture is refused before the release gate'

    foreach ($errorText in @('Fixture checkout is dirty.', 'Fixture official CI is pending.')) {
        $state.GateError = $errorText
        $null = Invoke-Scenario @('1', '3') $errorText
        Assert-Condition ($state.Prompts.Count -eq 2) 'A failed gate led to a preparation prompt.'
    }
    $state.GateError = ''
    Write-Host 'PASS dirty checkout and pending exact-commit CI stop before inputs'

    $fresh = Join-Path $root 'new release with spaces'
    $env:WINCORE_MENU_TEST_SDK = 'unavailable'
    $null = Invoke-Scenario @('1', '3') 'Instale o SDK .NET 77.1.2'
    $env:WINCORE_MENU_TEST_SDK = $fixtureSdk
    $env:WINCORE_MENU_TEST_VS = Join-Path $root 'missing visual studio'
    $null = Invoke-Scenario @('1', $fresh, '3') 'incluindo link.exe'
    $env:WINCORE_MENU_TEST_VS = $visualStudio
    Assert-Condition (!(Test-Path -LiteralPath $fresh)) 'Preflight created the release directory.'
    Write-Host 'PASS required SDK and native linker errors'

    Set-Content -LiteralPath $props -Value ($propsTemplate -f '1.0.0-rc.15')
    $null = Invoke-Scenario @('1', $fresh, '3') 'precisa ser posterior a v1.0.0-rc.15'
    Set-Content -LiteralPath $props -Value ($propsTemplate -f $fixtureVersion)
    $state.Published = 'v9.0.0'
    $null = Invoke-Scenario @('1', $fresh, '3') 'precisa ser posterior a v9.0.0'
    $state.Published = 'v1.0.0-rc.14'
    Write-Host 'PASS reserved rc.15 and already distributed newer version'

    $null = Invoke-Scenario @('1', $fresh, $publicKey, ('0' * 64), '3') 'diverge do valor aprovado'
    $null = Invoke-Scenario @('1', $fresh, $publicKey, $pin, (Join-Path $root 'missing.exe'), '3') 'executável P-256 provisionado'
    Assert-Condition ($state.PrivatePrompts -eq 0 -and $state.Builds -eq 0) 'Failed public preflight asked for custody.'
    Write-Host 'PASS wrong fingerprint and missing signer stop before custody'

    $buildsBeforeCheckout = $state.Builds
    $state.CheckoutStatus = 'Stale'
    $null = Invoke-Scenario @('1', 'não', '3') 'Atualização não autorizada'
    Assert-Condition ($state.Builds -eq $buildsBeforeCheckout -and $state.Prompts.Count -eq 3) 'A refused checkout update changed the release state.'
    $state.CheckoutStatus = 'Current'
    Write-Host 'PASS declined fast-forward stops before any preparation'

    $state.CheckoutStatus = 'Stale'
    $callsBefore = $state.CheckoutCalls
    $updated = Join-Path $root 'updated preflight'
    $null = Invoke-Scenario @('1', 'ATUALIZAR', $updated, $publicKey, ('0' * 64), '3') 'Checkout atualizado:'
    Assert-Condition ($state.CheckoutCalls -eq $callsBefore + 2 -and $state.Builds -eq $buildsBeforeCheckout -and $state.PrivatePrompts -eq 0) 'The accepted fast-forward did not repeat the gate or asked for custody.'
    Assert-Condition (!(Test-Path -LiteralPath $updated)) 'The accepted fast-forward created the release folder.'
    $state.CheckoutStatus = 'Current'
    Write-Host 'PASS accepted fast-forward, identity recheck and no custody prompt'

    $state.CheckoutStatus = 'Stale'
    $state.RestartRequired = $true
    $null = Invoke-Scenario @('1', 'ATUALIZAR') 'Feche esta janela'
    Assert-Condition ($state.Builds -eq $buildsBeforeCheckout) 'A required restart continued into preparation.'
    $state.RestartRequired = $false
    $state.CheckoutStatus = 'Current'
    Write-Host 'PASS changed automation scripts require a safe restart'

    $state.CheckoutError = 'Fixture origin is incompatible.'
    $null = Invoke-Scenario @('1', '3') 'Fixture origin is incompatible.'
    Assert-Condition ($state.Prompts.Count -eq 2 -and $state.Builds -eq $buildsBeforeCheckout) 'A checkout identity failure reached preparation.'
    $state.CheckoutError = ''
    Write-Host 'PASS checkout identity failure stops before inputs'

    $notesRejected = Join-Path $root 'notes rejected'
    $approvedNotesSha = $fixtureSha
    $fixtureSha = $shaWithWrongNotes
    $null = Invoke-Scenario @('1', $notesRejected, '3') 'Notas oficiais incompatíveis'
    Assert-Condition ($state.Builds -eq $buildsBeforeCheckout -and $state.PrivatePrompts -eq 0 -and
        ($state.Prompts -notmatch 'SPKI público').Count -eq $state.Prompts.Count) 'Invalid notes reached signing inputs.'
    $fixtureSha = $approvedNotesSha
    Write-Host 'PASS invalid notes stop before signing inputs and build'

    $directPublisher = Join-Path $tools 'Publish-GitHubRelease.ps1'
    $env:WINCORE_P256_PRIVATE_KEY_FILE = $null
    try {
        try {
            & $directPublisher -ReleaseDirectory $root -Commit $fixtureSha
            throw 'The direct publisher accepted missing notes.'
        } catch {
            if ($_.Exception.Message -notmatch 'Provide -NotesFile') { throw }
        }
        $wrongNotesFile = Join-Path $root 'different approved-looking notes.md'
        [IO.File]::WriteAllText($wrongNotesFile, ($validNotes + "`n- Conteúdo diferente."))
        try {
            & $directPublisher -ReleaseDirectory $root -Commit $fixtureSha -NotesFile $wrongNotesFile
            throw 'The direct publisher accepted different notes.'
        } catch {
            if ($_.Exception.Message -notmatch 'differ from the approved commit') { throw }
        }
    } finally { $env:WINCORE_P256_PRIVATE_KEY_FILE = 'inherited-test-marker' }
    Assert-Condition ($state.Uploads.Count -eq 0) 'Invalid notes reached the remote publisher.'
    Write-Host 'PASS direct publication requires the approved bilingual notes'

    $race = Join-Path $root 'reserved by someone else'
    $reserveDuringPrompt = {
        $null = New-Item -ItemType Directory -Path $race
        [IO.File]::WriteAllText((Join-Path $race 'keep.txt'), 'existing')
        $custodyMarker
    }
    $null = Invoke-Scenario @('1', $race, $publicKey, $pin, $signer, $reserveDuringPrompt, '3') 'reservar uma pasta nova'
    Assert-Condition ($state.Builds -eq 0 -and @(Get-ChildItem -LiteralPath $race -Force).Count -eq 1) 'Concurrent reservation touched an existing folder.'
    Write-Host 'PASS staging acquired concurrently is never reused'

    $failed = Join-Path $root 'failed build'
    $state.FailBuild = $true
    $null = Invoke-Scenario @('1', $failed, $publicKey, $pin, $signer, $custodyMarker, '2', '3') '[caminho protegido]'
    $state.FailBuild = $false
    $evidence = Join-Path $failed 'evidence.txt'
    Assert-Condition ((Get-Content -LiteralPath $evidence -Raw) -ceq 'preserve') 'Build evidence was removed.'
    $null = Invoke-Scenario @('1', $failed, 'VALIDAR', $publicKey, $pin, '2', '3') 'Retome pela opção 1'
    Assert-Condition ($state.Builds -eq 1 -and $state.Checks -eq 0) 'The incomplete folder was passed to build or verification.'
    Write-Host 'PASS build failure redaction, environment cleanup and partial folder preservation'

    $output = Invoke-Scenario @('1', ('"' + $fresh + '"'), $publicKey, $pin, $signer, $custodyMarker, '3') 'validada. SHA'
    Assert-Condition ($state.Builds -eq 2 -and $state.Smokes.Count -eq 3 -and $state.Checks -eq 1) 'Not all preparation checks ran.'
    Assert-Condition ($state.Smokes[0].StartsWith('"--verify-wincore-package"') -and
        $state.Smokes[1].StartsWith('"--verify-wincore-release"') -and $state.Smokes[2] -ceq '"--quiet"') 'Wrong smoke sequence.'
    Assert-Condition (([regex]::Matches($output, '(?m)^[a-f0-9]{64}  ')).Count -eq 8) 'Expected eight reported SHA-256 hashes.'
    Write-Host 'PASS signed build delegation, all smokes and eight hashes'

    $resume = @('1', $fresh, 'VALIDAR', $publicKey, $pin)
    $privatePromptsAfterBuild = $state.PrivatePrompts
    $validNotesSha = $fixtureSha
    $beforeNotesChecks = @(Get-ChildItem -LiteralPath $fresh -File | Get-FileHash | Select-Object -ExpandProperty Hash)
    $notesFailures = @(
        @{ Sha = $shaWithoutNotes; Expected = 'Notas oficiais ausentes' }
        @{ Sha = $shaWithWrongNotes; Expected = 'Notas oficiais incompatíveis' }
        @{ Sha = $shaWithEmptyNotes; Expected = 'Notas oficiais incompatíveis' }
    )
    foreach ($failure in $notesFailures) {
        $fixtureSha = $failure.Sha
        $null = Invoke-Scenario ($resume + @('2', '3')) $failure.Expected
        Assert-Condition (($state.Prompts -notmatch 'Owner approval').Count -eq $state.Prompts.Count) 'Invalid notes reached the publisher.'
    }
    $fixtureSha = $validNotesSha
    $afterNotesChecks = @(Get-ChildItem -LiteralPath $fresh -File | Get-FileHash | Select-Object -ExpandProperty Hash)
    Assert-Condition (($state.Uploads.Count -eq 0) -and $beforeNotesChecks.Count -eq 8 -and
        (($beforeNotesChecks -join ',') -ceq ($afterNotesChecks -join ','))) 'Invalid notes triggered an upload or changed the assets.'
    Assert-Condition ($state.PrivatePrompts -eq $privatePromptsAfterBuild) 'Checking notes asked for custody.'
    Write-Host 'PASS missing, mismatched and empty notes block only publication and preserve assets'

    $state.TagAvailable = $false
    $null = Invoke-Scenario ($resume + @('2', '3')) 'Fixture tag rejected.'
    Assert-Condition ($state.Uploads.Count -eq 0 -and $state.PrivatePrompts -eq $privatePromptsAfterBuild) 'Tag refusal or resume bypassed custody isolation.'
    $state.TagAvailable = $true
    Set-Content -LiteralPath $auditBlocker -Value 'blocked'
    $null = Invoke-Scenario ($resume + @('2', '3')) 'Final distribution security check failed.'
    Assert-Condition ($state.Uploads.Count -eq 0) 'A blocked security audit triggered an upload.'
    Remove-Item -LiteralPath $auditBlocker
    $null = Invoke-Scenario ($resume + @('2', 'cancel', '3')) 'Publication was not authorized.'
    Assert-Condition ($state.Uploads.Count -eq 0) 'Refused confirmation triggered an upload.'
    Write-Host 'PASS resume requires no custody, missing tag and declined publication'

    $approval = "v$fixtureVersion $fixtureSha"
    $state.ChangeTagAfterDraft = $true
    $null = Invoke-Scenario ($resume + @('2', $approval, '3')) 'Se ficou um rascunho'
    Assert-Condition (($state.Uploads -join ',') -ceq 'create-draft') 'Changed remote tag did not leave the draft private.'
    $state.ChangeTagAfterDraft = $false
    $state.TagAvailable = $true
    $state.Uploads.Clear()
    $null = Invoke-Scenario ($resume + @('2', $approval, '3')) 'already has a release or draft'
    Assert-Condition ($state.Uploads.Count -eq 0) 'Retry duplicated a draft.'
    $state.Draft = $false
    $state.CorruptUpload = $true
    $null = Invoke-Scenario ($resume + @('2', $approval, '3')) 'did not confirm the verified bytes'
    Assert-Condition (($state.Uploads -join ',') -ceq 'create-draft') 'A corrupt upload was promoted.'
    $state.Draft = $false
    $state.CorruptUpload = $false
    $state.Uploads.Clear()
    $state.ReadTimeouts = 2
    $null = Invoke-Scenario ($resume + @('2', $approval, '3')) 'publicada no GitHub'
    Assert-Condition (($state.Uploads -join ',') -ceq 'create-draft,promote-draft') 'Draft and promotion did not run in order.'
    Assert-Condition ($state.NoteFiles.Count -eq 3 -and $state.ReadTimeouts -eq 0) 'Draft notes or bounded read retries were not verified.'
    foreach ($tempNotes in $state.NoteFiles) {
        Assert-Condition (!(Test-Path -LiteralPath $tempNotes)) 'Temporary notes were left behind after publication.'
    }
    Write-Host 'PASS approved UTF-8 notes, draft-only failure and confirmed promotion'

    $state.Uploads.Clear()
    $sums = Join-Path $fresh 'SHA256SUMS.txt'
    $mutate = { [IO.File]::WriteAllText($sums, 'modified after validation'); '2' }
    $null = Invoke-Scenario ($resume + @($mutate, '2', '3')) 'Os artefatos validados já não estão disponíveis ou mudaram'
    Assert-Condition ($state.Uploads.Count -eq 0 -and ($state.Prompts -notmatch 'Owner approval').Count -eq $state.Prompts.Count) 'Changed assets reached the publisher.'
    Write-Host 'PASS post-validation artifact modification disables publication'

    $state.FailRecovery = $true
    $null = Invoke-Scenario ($resume + @('2', '3')) 'WinCoreManager.Recover.exe falhou, código 6'
    $preserved = @(Get-ChildItem -LiteralPath $root -Directory -Filter 'wincore-inspection-*')
    Assert-Condition ($preserved.Count -eq 1 -and $state.Uploads.Count -eq 0) 'Recovery failure lost evidence or enabled publication.'
    Write-Host 'PASS recovery smoke failure preserves inspection and blocks publication'
} finally {
    foreach ($name in $originalEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($name, $originalEnvironment[$name], 'Process')
    }
    $target = Get-Item -LiteralPath $root
    if ($target.Parent.FullName -ieq $temp -and $target.Name -cmatch '^wincore-menu-[a-f0-9]{32}$' -and
        !($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $target.FullName -Recurse -Force
    }
}
