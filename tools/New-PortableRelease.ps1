<#
.SYNOPSIS
Builds both Windows x64 distributions, corresponding source, distribution manifest, optional P-256 signatures and SHA256SUMS.txt.
.DESCRIPTION
By default the administrative gates and production update trust are closed. Nothing is installed on this computer.
Update authentication uses an external P-256 signer (-PortablePublicKeyFile and -PortableSigner).
Authenticode options remain solely for privileged components
such as SensorHost / SensorSetup when -EnableAdvancedSetup is requested.
Requires the .NET SDK from global.json and the Visual C++ build tools (native AOT for WinCore.SensorSetup).
#>
[CmdletBinding()]
param(
    [string] $Dotnet = 'dotnet',
    [string] $ReleaseDirectory,
    [string] $InnoCompiler,
    [string] $SecurityEvidenceDirectory,
    [string] $RuntimeVersion,
    [string] $SignTool,
    [ValidatePattern('^[0-9a-fA-F]{40}$')] [string] $CodeSigningThumbprint,
    [ValidatePattern('^[0-9a-fA-F]{64}$')] [string] $PublisherCertificateSha256,
    [uri] $TimestampUrl,
    [switch] $EnableAdvancedSetup,
    [switch] $PublishedBuild,
    # Published builds: the exact commit to distribute (defaults to HEAD); it must be clean, pushed and CI-green.
    [ValidatePattern('^[0-9a-f]{40}$')] [string] $Commit,
    [string] $PortablePublicKeyFile,
    [string] $PortableSigner,
    [ValidatePattern('^[0-9a-fA-F]{64}$')] [string] $ApprovedSpkiSha256,
    [switch] $LegacyUnsigned
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$encoding = [Text.UTF8Encoding]::new($false)
$globalJson = Get-Content -LiteralPath (Join-Path $repo 'global.json') -Raw | ConvertFrom-Json
$requiredSdk = $globalJson.sdk.version
if ($Dotnet -eq 'dotnet') {
    $ErrorActionPreference = 'Continue'
    $listedSdks = @(& $Dotnet --list-sdks 2>$null)
    $ErrorActionPreference = 'Stop'
    if (!($listedSdks | Where-Object { $_ -match "^$([regex]::Escape($requiredSdk))\s" }) -and
        (Test-Path -LiteralPath "$env:USERPROFILE\.dotnet\dotnet.exe")) {
        $Dotnet = "$env:USERPROFILE\.dotnet\dotnet.exe"
    }
}

# Provenance: a published build comes only from a fixed, clean, pushed and CI-green commit (no bypass).
# Candidate builds record the commit and mark a dirty tree; they are never distributable.
if ($PublishedBuild) {
    $gateArguments = @{ LegacyUnsigned = $LegacyUnsigned }
    if ($Commit) { $gateArguments.Commit = $Commit }
    $sourceCommit = & (Join-Path $PSScriptRoot 'Assert-ReleaseGate.ps1') @gateArguments
    $commitLabel = $sourceCommit
} else {
    $sourceCommit = (git.exe -C $repo rev-parse HEAD).Trim()
    $commitLabel = if (@(git.exe -C $repo status --porcelain --untracked-files=all)) { "$sourceCommit-dirty" } else { $sourceCommit }
}
if ($sourceCommit -cnotmatch '^[0-9a-f]{40}$') { throw 'Could not determine the source commit.' }

[xml] $props = Get-Content -LiteralPath (Join-Path $repo 'Directory.Build.props') -Raw
$minimumRuntime = [version] $props.Project.PropertyGroup.WinCoreRuntimeVersion
if (!$RuntimeVersion) { $RuntimeVersion = $minimumRuntime.ToString() }
$runtime = $RuntimeVersion -as [version]
if ($null -eq $runtime -or $runtime.Major -ne $minimumRuntime.Major -or $runtime.Minor -ne $minimumRuntime.Minor -or
    $runtime.Revision -ne -1 -or $runtime -lt $minimumRuntime) {
    throw "RuntimeVersion must be a stable .NET $($minimumRuntime.Major).$($minimumRuntime.Minor) patch at least $minimumRuntime."
}
$version = $props.Project.PropertyGroup.Version.'#text'
if ($version -cnotmatch '^(\d+\.\d+\.\d+)(?:-rc\.(\d+))?$') { throw "Invalid version: $version" }

$signed = [bool]($SignTool -or $CodeSigningThumbprint -or $PublisherCertificateSha256 -or $TimestampUrl)
if ($signed) {
    if (!$SignTool -or !$CodeSigningThumbprint -or !$PublisherCertificateSha256 -or
        !$TimestampUrl -or !$TimestampUrl.IsAbsoluteUri -or $TimestampUrl.Scheme -ne 'https' -or
        $TimestampUrl.UserInfo -or $TimestampUrl.AbsoluteUri.Contains('$')) {
        throw 'Authenticode signing requires the Windows SDK SignTool, a certificate thumbprint, its independently confirmed SHA-256, and an HTTPS timestamp URL.'
    }
    $SignTool = (Resolve-Path -LiteralPath $SignTool).Path
    if ([IO.Path]::GetFileName($SignTool) -ine 'signtool.exe' -or $SignTool.Contains('$') -or
        (Get-AuthenticodeSignature -LiteralPath $SignTool).Status -ne 'Valid') {
        throw 'Use a trusted Windows SDK signtool.exe.'
    }
    $cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$CodeSigningThumbprint"
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $actualPin = ([BitConverter]::ToString($sha.ComputeHash($cert.RawData))).Replace('-', '') }
    finally { $sha.Dispose() }
    if (!$cert.HasPrivateKey -or $actualPin -ine $PublisherCertificateSha256 -or
        !($cert.EnhancedKeyUsageList | Where-Object { $_.ObjectId -eq '1.3.6.1.5.5.7.3.3' }) -or
        $cert.NotBefore -gt (Get-Date) -or $cert.NotAfter -le (Get-Date)) {
        throw 'The provisioned certificate does not match the expected production code-signing identity.'
    }
}
if ($EnableAdvancedSetup -and !$signed) {
    throw 'Advanced Setup requires validated production Authenticode signing options.'
}

if (!$PortablePublicKeyFile -and $env:WINCORE_PORTABLE_PUBLIC_KEY_FILE) { $PortablePublicKeyFile = $env:WINCORE_PORTABLE_PUBLIC_KEY_FILE }
if (!$PortableSigner -and $env:WINCORE_PORTABLE_SIGNER) { $PortableSigner = $env:WINCORE_PORTABLE_SIGNER }
$signPortable = [bool]($PortablePublicKeyFile -or $PortableSigner)
if ($LegacyUnsigned -and (!$PublishedBuild -or $signPortable -or $ApprovedSpkiSha256)) {
    throw 'The legacy mode requires an explicitly unsigned published build.'
}
if ($PublishedBuild -and !$LegacyUnsigned -and (!$signPortable -or !$ApprovedSpkiSha256)) {
    throw 'Published builds require P-256 signing and the approved SPKI fingerprint.'
}
if ($signPortable) {
    if (!$PortablePublicKeyFile -or !$PortableSigner) {
        throw 'Portable authentication requires both -PortablePublicKeyFile and -PortableSigner.'
    }
    $PortableSigner = (Resolve-Path -LiteralPath $PortableSigner).Path
    $portableKey = (Get-Content -LiteralPath $PortablePublicKeyFile -Raw).Trim()
    if ($portableKey -cnotmatch '^[A-Za-z0-9+/]{122}==$|^[A-Za-z0-9+/]{122,123}=$') {
        throw 'Use a base64 DER P-256 SubjectPublicKeyInfo public key.'
    }
}

$advancedGate = $EnableAdvancedSetup.ToString().ToLowerInvariant()
$buildChannel = if ($PublishedBuild) { 'Published' } else { 'Candidate' }
$updatePins = @("-p:WinCoreBuildChannel=$buildChannel", "-p:WinCoreReleaseCommit=$commitLabel")
if ($signPortable) { $updatePins += "-p:WinCoreUpdatePublisherPublicKey=$portableKey" }
# The native AOT link step locates the C++ tools through vswhere.
$env:PATH += ";${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"

if (!$ReleaseDirectory) { $ReleaseDirectory = Join-Path $repo "artifacts/release-$version" }
$release = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ReleaseDirectory)
$zipName = "WinCoreManager-$version-win-x64-portable.zip"
$sourceName = "WinCoreManager-$version-source.zip"
$setupName = "WinCoreManager-$version-win-x64-setup.exe"
$distributionName = "WinCoreManager-$version-win-x64-distribution.txt"
$zip = Join-Path $release $zipName
$sourceZip = Join-Path $release $sourceName
$sums = Join-Path $release 'SHA256SUMS.txt'
$expected = @($zip, $sourceZip, $sums, "$zip.sig")
foreach ($name in $setupName, $distributionName) {
    $expected += (Join-Path $release $name), (Join-Path $release "$name.sig")
}
foreach ($file in $expected) {
    if (Test-Path -LiteralPath $file) { throw "Release artifact already exists: $file" }
}
$null = New-Item -ItemType Directory -Force -Path $release
$scratch = (New-Item -ItemType Directory -Path (Join-Path $release ".build-$([guid]::NewGuid().ToString('N'))")).FullName
$portable = Join-Path $scratch 'WinCoreManager'

function Get-Sha256([string] $Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Set-LegacyCompatibleSpanishLayout([string] $Directory) {
    foreach ($culture in 'es', 'es-ES') {
        $satellites = Join-Path $Directory $culture
        if (!(Test-Path -LiteralPath $satellites -PathType Container)) { continue }
        foreach ($file in Get-ChildItem -LiteralPath $satellites -Force) {
            if ($file -isnot [IO.FileInfo] -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
                $file.Name -cnotmatch '^[A-Za-z0-9._-]+\.resources\.dll$') {
                throw "Unexpected Spanish resource payload: $($file.Name)"
            }
            $target = Join-Path $Directory "$($file.BaseName).$culture.dll"
            if (Test-Path -LiteralPath $target) { throw "Spanish resource destination already exists: $target" }
            Move-Item -LiteralPath $file.FullName -Destination $target
        }
        [IO.Directory]::Delete($satellites)
    }
    if (!(Test-Path -LiteralPath (Join-Path $Directory 'WinCoreManager.resources.es.dll') -PathType Leaf)) {
        throw 'Missing packaged Spanish application resources.'
    }
}

function Set-PortableWebView2Layout([string] $Directory) {
    # The win-x64 SDK output includes a root loader and a copy under runtimes.
    # Keep the root loader used by WebView2 and the portable manifest.
    $loader = Get-Item -LiteralPath (Join-Path $Directory 'WebView2Loader.dll') -Force
    if ($loader -isnot [IO.FileInfo] -or ($loader.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Expected a regular x64 WebView2Loader.dll at the portable root.'
    }
    $duplicate = Join-Path $Directory 'runtimes/win-x64/native/WebView2Loader.dll'
    if (Test-Path -LiteralPath $duplicate) {
        $copy = Get-Item -LiteralPath $duplicate -Force
        if ($copy -isnot [IO.FileInfo] -or ($copy.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            (Get-Sha256 $loader.FullName) -cne (Get-Sha256 $copy.FullName)) {
            throw 'The portable and SDK copies of the x64 WebView2 loader differ.'
        }
        Remove-Item -LiteralPath $duplicate
    }
    foreach ($name in 'Microsoft.Web.WebView2.Core.xml', 'Microsoft.Web.WebView2.WinForms.xml', 'Microsoft.Web.WebView2.Wpf.xml') {
        $documentation = Join-Path $Directory $name
        if (Test-Path -LiteralPath $documentation -PathType Leaf) { Remove-Item -LiteralPath $documentation }
    }
}

function Remove-IdenticalVersionedDac([string] $Directory) {
    $dac = Join-Path $Directory 'mscordaccore.dll'
    $aliases = Get-ChildItem -LiteralPath $Directory -File -Filter 'mscordaccore_amd64_amd64_*.dll'
    foreach ($alias in $aliases) {
        # Keep the canonical DAC and remove only a byte-identical regular file from the publisher output.
        if ($alias.Name -cmatch '^mscordaccore_amd64_amd64_[0-9.]+\.dll$' -and
            !($alias.Attributes -band [IO.FileAttributes]::ReparsePoint) -and
            (Test-Path -LiteralPath $dac -PathType Leaf) -and
            !((Get-Item -LiteralPath $dac).Attributes -band [IO.FileAttributes]::ReparsePoint) -and
            (Get-Sha256 $alias.FullName) -ceq (Get-Sha256 $dac)) {
            Remove-Item -LiteralPath $alias.FullName
            Write-Host "Kept mscordaccore.dll and removed identical runtime copy $($alias.Name)."
        }
    }
}

function New-CorrespondingSource([string] $Destination) {
    if (($PublishedBuild -and $signPortable) -or (!$PublishedBuild -and $commitLabel -ceq $sourceCommit)) {
        & git.exe -C $repo archive --format=zip "--prefix=WinCoreManager-$version-source/" "--output=$Destination" $sourceCommit
        if ($LASTEXITCODE -ne 0) { throw 'Could not archive the approved source commit.' }
        $sourceArchive = [IO.Compression.ZipFile]::Open($Destination, [IO.Compression.ZipArchiveMode]::Update)
        try {
            $name = "WinCoreManager-$version-source/SOURCE-COMMIT.txt"
            if ($sourceArchive.GetEntry($name)) { throw 'SOURCE-COMMIT.txt is reserved for package provenance.' }
            $writer = [IO.StreamWriter]::new($sourceArchive.CreateEntry($name).Open(), $encoding)
            try { $writer.Write($commitLabel + [char]10) } finally { $writer.Dispose() }
        } finally { $sourceArchive.Dispose() }
        return
    }
    $directories = @('src', 'tools', 'tests', 'distribution', 'installer', '.github', 'docs/assets')
    $files = @('global.json', 'Directory.Build.props', 'WinCoreManager.sln', '.gitignore', '.editorconfig',
        'README.md', 'CHANGELOG.md', 'CONTRIBUTING.md', 'SECURITY.md', 'LICENSE',
        'THIRD-PARTY-NOTICES.md', 'docs/README.pt-BR.md', 'docs/LICENSING.md', 'docs/UPDATER-P256.md', 'tasks/RECUPERACAO-RECOVERY.md')
    if (Test-Path -LiteralPath (Join-Path $repo '.git')) {
        # Tracked files only: untracked work never leaks into the distributed source.
        $files += @(git.exe -c core.quotepath=false ls-files --cached -- @directories)
        if ($LASTEXITCODE -ne 0) { throw 'Could not enumerate repository source files.' }
    } else {
        foreach ($directory in $directories) {
            $files += @(Get-ChildItem -LiteralPath (Join-Path $repo $directory) -File -Force -Recurse |
                ForEach-Object { $_.FullName.Substring($repo.Length + 1).Replace('\', '/') } |
                Where-Object { $_ -notmatch '(^|/)(bin|obj|artifacts|TestResults|\.vs|\.git)(/|$)|\.(pfx|key|pem|trx|zip|tmp)$' })
        }
    }
    $sourceArchive = [IO.Compression.ZipFile]::Open($Destination, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in ($files | Sort-Object -CaseSensitive -Unique)) {
            $path = [IO.Path]::GetFullPath((Join-Path $repo $file))
            if (!$path.StartsWith($repo + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
                throw "Invalid source path: $file"
            }
            if (!(Test-Path -LiteralPath $path -PathType Leaf)) { continue }
            if ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Unexpected source link: $file"
            }
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($sourceArchive, $path,
                "WinCoreManager-$version-source/$($file.Replace('\', '/'))", [IO.Compression.CompressionLevel]::Optimal)
        }
        $commitEntry = $sourceArchive.CreateEntry("WinCoreManager-$version-source/SOURCE-COMMIT.txt")
        $writer = [IO.StreamWriter]::new($commitEntry.Open(), $encoding)
        try { $writer.Write($commitLabel + [char]10) } finally { $writer.Dispose() }
        foreach ($required in @('LICENSE', 'distribution/licenses/LICENSE-WinCore-Original-MIT.txt', 'distribution/licenses/NOTICE-StellarHub.md', 'distribution/licenses/NOTICE-BCUninstaller.md',
            'global.json', 'tools/New-PortableRelease.ps1', 'src/WinCoreManager/WinCoreManager.csproj')) {
            if (!(Test-Path -LiteralPath (Join-Path $repo $required))) { throw "Missing corresponding source: $required" }
        }
    } finally { $sourceArchive.Dispose() }
}

function Confirm-ProductionSignature([string] $Path) {
    & $SignTool verify /pa /all /tw $Path | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Authenticode validation failed: $Path" }
    $proof = Get-AuthenticodeSignature -LiteralPath $Path
    if ($null -eq $proof.SignerCertificate) { throw "Missing Authenticode signer: $Path" }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $actualPin = ([BitConverter]::ToString($sha.ComputeHash($proof.SignerCertificate.RawData))).Replace('-', '') }
    finally { $sha.Dispose() }
    if ($proof.Status -ne 'Valid' -or $null -eq $proof.TimeStamperCertificate -or
        $proof.SignerCertificate.Thumbprint -ine $CodeSigningThumbprint -or $actualPin -ine $PublisherCertificateSha256) {
        throw "Unexpected signer or timestamp: $Path"
    }
}

function Protect-ProductionBinary([string] $Path) {
    if (!$signed) { return }
    & $SignTool sign /sha1 $CodeSigningThumbprint /fd SHA256 /tr $TimestampUrl.AbsoluteUri /td SHA256 $Path | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Authenticode signing failed: $Path" }
    Confirm-ProductionSignature $Path
}

function Protect-PortableContent([string] $Path) {
    # The signer receives two file paths. Its private key stays under the publisher's control outside repository and artifacts.
    $global:LASTEXITCODE = 0
    & $PortableSigner $Path "$Path.sig" | Out-Host
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath "$Path.sig") -or (Get-Item -LiteralPath "$Path.sig").Length -ne 64) {
        throw "Expected a 64-byte IEEE P1363 ECDSA signature: $Path.sig"
    }
}

function Publish-Project([string] $Name, [string] $Destination, [string[]] $ExtraArguments) {
    $options = @(
        '-c', 'Release', '-r', 'win-x64', '-warnaserror', '--nologo',
        '-p:DebugType=None', '-p:DebugSymbols=false', '-p:IncludeSourceRevisionInInformationalVersion=false',
        '-p:ContinuousIntegrationBuild=true', "-p:WinCoreSensorAdministrativeHomologated=$advancedGate",
        '--artifacts-path', (Join-Path $scratch "build/$Name"), '-o', $Destination
    )
    & $Dotnet publish "src/$Name/$Name.csproj" @options @ExtraArguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Publish failed for $Name ($LASTEXITCODE)." }
}

function Assert-Exit([string] $Image, [int] $Expected, [string[]] $Arguments, [int] $TimeoutMilliseconds = 30000) {
    $start = @{ FilePath = $Image; WorkingDirectory = (Split-Path -Parent $Image); WindowStyle = 'Hidden'; PassThru = $true }
    if ($Arguments) { $start.ArgumentList = @($Arguments | ForEach-Object { '"' + $_ + '"' }) -join ' ' }
    $process = Start-Process @start
    try {
        $null = $process.Handle
        if (!$process.WaitForExit($TimeoutMilliseconds)) {
            try {
                if (!$process.HasExited) { $process.Kill() }
                if (!$process.WaitForExit(10000)) { Write-Warning "The timed-out probe is still running: $Image" }
            } catch {
                Write-Warning "Could not stop the timed-out probe: $($_.Exception.Message)"
            }
            throw "$Image timed out after $TimeoutMilliseconds ms."
        }
        if ($process.ExitCode -ne $Expected) { throw "$Image $Arguments returned $($process.ExitCode), expected $Expected." }
    } finally { $process.Dispose() }
}

$buildFailed = $false
Push-Location -LiteralPath $repo
try {
    $selfContained = @('--self-contained', 'true', "-p:RuntimeFrameworkVersion=$RuntimeVersion")
    $hostDirectory = Join-Path $portable 'SensorHost'
    # SensorHost stays framework-dependent: it uses the machine-wide .NET runtime, serviced by Windows.
    Publish-Project 'WinCore.SensorHost' $hostDirectory @('--self-contained', 'false', '-p:PublishSingleFile=true')
    Protect-ProductionBinary (Join-Path $hostDirectory 'WinCore.SensorHost.exe')
    $hostPayload = [ordered]@{
        'WinCore.SensorHost.exe' = 'WinCoreSensorHostSha256'
        'MonoPosixHelper.dll'    = 'WinCoreSensorHostMonoSha256'
        'libMonoPosixHelper.dll' = 'WinCoreSensorHostLibMonoSha256'
    }
    $actual = @(Get-ChildItem -LiteralPath $hostDirectory -Recurse -File | ForEach-Object { $_.FullName.Substring($hostDirectory.Length + 1) })
    if (Compare-Object @($hostPayload.Keys) $actual -CaseSensitive) { throw 'Unexpected SensorHost payload.' }
    $pins = @(foreach ($name in $hostPayload.Keys) { "-p:$($hostPayload[$name])=$(Get-Sha256 (Join-Path $hostDirectory $name))" })
    if ($signed) { $pins += "-p:WinCoreSensorSetupSignerSha256=$PublisherCertificateSha256" }

    $setupOutput = Join-Path $scratch 'sensor-setup'
    Publish-Project 'WinCore.SensorSetup' $setupOutput (@('-p:PublishAot=true', "-p:RuntimeFrameworkVersion=$RuntimeVersion") + $pins)
    $helperSetup = Join-Path $setupOutput 'WinCore.SensorSetup.exe'
    Protect-ProductionBinary $helperSetup
    $null = New-Item -ItemType Directory -Force -Path $portable
    Copy-Item -LiteralPath $helperSetup -Destination $portable
    $pins += "-p:WinCoreSensorSetupSha256=$(Get-Sha256 $helperSetup)"

    Publish-Project 'WinCoreManager' $portable ($pins + $updatePins + $selfContained)
    Set-PortableWebView2Layout $portable
    Remove-IdenticalVersionedDac $portable
    Set-LegacyCompatibleSpanishLayout $portable
    $aotAssets = Join-Path $scratch 'build/WinCore.SensorSetup/obj/WinCore.SensorSetup/project.assets.json'
    $securityTool = Join-Path $PSScriptRoot 'distribution_runtime.py'
    & python $securityTool record-aot $aotAssets $helperSetup $RuntimeVersion (Join-Path $portable 'Licencas/WinCoreManager-NativeAOT.txt')
    if ($LASTEXITCODE -ne 0) { throw 'Cannot record the SensorSetup NativeAOT toolchain.' }
    Protect-ProductionBinary (Join-Path $portable 'WinCoreManager.exe')
    Protect-ProductionBinary (Join-Path $portable 'WinCoreManager.dll')

    $updaterOutput = Join-Path $scratch 'updater'
    Publish-Project 'WinCoreManager.Update' $updaterOutput ($selfContained + @('-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:PublishTrimmed=true', '-p:EnableCompressionInSingleFile=false') + $updatePins)
    $updater = Join-Path $updaterOutput 'WinCoreManager.Update.exe'
    Protect-ProductionBinary $updater
    $null = New-Item -ItemType Directory -Path (Join-Path $portable 'Recovery'), (Join-Path $portable 'Data')
    Copy-Item -LiteralPath $updater -Destination $portable
    Copy-Item -LiteralPath $updater -Destination (Join-Path $portable 'Recovery/WinCoreManager.Recover.exe')
    Copy-Item -LiteralPath 'tasks/RECUPERACAO-RECOVERY.md' -Destination $portable
    # Delivered name stays MIGRACAO-PORTATIL.md (compatibility contract); the source is docs/PORTABLE-MIGRATION.md.
    Copy-Item -LiteralPath 'docs/PORTABLE-MIGRATION.md' -Destination (Join-Path $portable 'MIGRACAO-PORTATIL.md')
    [IO.File]::WriteAllText((Join-Path $portable 'settings.json'), '{"PortableMode":true}' + [char]10, $encoding)
    $declarationFiles = @('Recovery/WinCoreManager.Recover.declaration', 'Recovery/WinCoreManager.Recover.declaration.sig')
    if ($signPortable) {
        # S4: publisher-signed identity of the fixed recoverer. The text must equal RecoveryDeclaration.Expected
        # (recovery-contract = RecoveryDeclaration.Contract); the smoke below verifies it with the app's own code.
        $sha = [Security.Cryptography.SHA256]::Create()
        try { $keyDigest = [BitConverter]::ToString($sha.ComputeHash([Convert]::FromBase64String($portableKey))).Replace('-', '') }
        finally { $sha.Dispose() }
        $recoverDigest = (Get-Sha256 (Join-Path $portable 'Recovery/WinCoreManager.Recover.exe')).ToUpperInvariant()
        $declaration = Join-Path $portable $declarationFiles[0]
        $text = "wincore-recovery-declaration/1`nexecutable=Recovery/WinCoreManager.Recover.exe`nsha256=$recoverDigest`n" +
            "recovery-contract=1`npublisher-key-sha256=$keyDigest`n"
        [IO.File]::WriteAllText($declaration, $text, $encoding)
        Protect-PortableContent $declaration
    }

    $excluded = @('settings.json', 'RECUPERACAO-RECOVERY.md', 'Recovery/WinCoreManager.Recover.exe') + $declarationFiles
    $paths = [string[]] @(Get-ChildItem -LiteralPath $portable -File -Recurse | ForEach-Object {
        $_.FullName.Substring($portable.Length + 1).Replace('\', '/')
    } | Where-Object { $_ -cnotin $excluded })
    [Array]::Sort($paths, [StringComparer]::Ordinal)
    $rows = foreach ($path in $paths) { "$(Get-Sha256 (Join-Path $portable $path))  $path" }
    $manifest = Join-Path $portable 'WinCoreManager.package.sha256'
    [IO.File]::WriteAllLines($manifest, [string[]] $rows, $encoding)
    if ($signPortable) { Protect-PortableContent $manifest }

    $draftZip = Join-Path $scratch $zipName
    $zipTool = Join-Path $PSScriptRoot 'Compress-PortablePayload.cs'
    & $Dotnet run --file $zipTool -- $portable $draftZip | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Could not compress the portable distribution.' }
    if ($signPortable) { Protect-PortableContent $draftZip }
    if (!$LegacyUnsigned) {
        $draftSetup = & (Join-Path $PSScriptRoot 'New-WinCoreInstaller.ps1') -Payload $portable -Destination $scratch -Version $version -Compiler $InnoCompiler
        & (Join-Path $PSScriptRoot 'Test-WinCoreInstallerParity.ps1') -PortableZip $draftZip -Installer $draftSetup -Version $version -Compiler $InnoCompiler -WorkRoot $scratch
        if ($signPortable) { Protect-PortableContent $draftSetup }
    }
    & (Join-Path $PSScriptRoot 'Test-PortableReleaseFootprint.ps1') -Package $draftZip -RequireWebView2 | Out-Host

    if (!$PublishedBuild -and $commitLabel -ceq $sourceCommit) {
        $currentCommit = git.exe -C $repo rev-parse HEAD
        if ($LASTEXITCODE -ne 0 -or $currentCommit -cne $sourceCommit) {
            throw 'The candidate source commit changed during the build.'
        }
        $currentChanges = @(git.exe -C $repo status --porcelain --untracked-files=all)
        if ($LASTEXITCODE -ne 0 -or $currentChanges.Count -ne 0) {
            throw 'The candidate working tree changed during the build.'
        }
    }
    $draftSource = Join-Path $scratch $sourceName
    New-CorrespondingSource $draftSource
    if (!$LegacyUnsigned) {
        $draftDistribution = Join-Path $scratch $distributionName
        $rows = @('wincore-distribution/1', "version=$version", "commit=$commitLabel",
            "$(Get-Sha256 $draftSetup)  $setupName",
            "$(Get-Sha256 $draftZip)  $zipName",
            "$(Get-Sha256 $draftSource)  $sourceName")
        [IO.File]::WriteAllText($draftDistribution, ($rows -join [char]10) + [char]10, $encoding)
        if ($signPortable) { Protect-PortableContent $draftDistribution }
    }

    # The binaries and source above must still correspond to the gated commit (no edits or checkout during the build).
    if ($PublishedBuild) {
        $null = & (Join-Path $PSScriptRoot 'Assert-ReleaseGate.ps1') -Commit $sourceCommit -LegacyUnsigned:$LegacyUnsigned
    }

    $final = (New-Item -ItemType Directory -Path (Join-Path $scratch 'final')).FullName
    $artifacts = @($draftZip, $draftSource)
    if (!$LegacyUnsigned) {
        $artifacts += $draftSetup, $draftDistribution
        if ($signPortable) { $artifacts += "$draftSetup.sig", "$draftDistribution.sig" }
    }
    Move-Item -LiteralPath $artifacts -Destination $final
    $checksums = @("$(Get-Sha256 (Join-Path $final $zipName))  $zipName",
        "$(Get-Sha256 (Join-Path $final $sourceName))  $sourceName")
    $mode = if ($PublishedBuild) { 'LegacyUnsigned' } else { 'UnsignedCandidate' }
    if ($signPortable) {
        Move-Item -LiteralPath "$draftZip.sig" -Destination $final
        $checksums += "$(Get-Sha256 (Join-Path $final "$zipName.sig"))  $zipName.sig"
        $mode = if ($PublishedBuild) { 'SignedPublished' } else { 'SignedCandidate' }
    }
    if (!$LegacyUnsigned) {
        $dualNames = @($setupName, $distributionName)
        if ($signPortable) { $dualNames += "$setupName.sig", "$distributionName.sig" }
        $checksums += foreach ($name in $dualNames) { "$(Get-Sha256 (Join-Path $final $name))  $name" }
    }
    [IO.File]::WriteAllLines((Join-Path $final 'SHA256SUMS.txt'), [string[]] $checksums, $encoding)
    $verification = @{
        ReleaseDirectory = $final; Mode = $mode; Version = $version; ExpectedCommit = $commitLabel
        PortablePublicKeyFile = $PortablePublicKeyFile; Dotnet = $Dotnet; RequireDual = !$LegacyUnsigned
    }
    if ($ApprovedSpkiSha256) { $verification.ApprovedSpkiSha256 = $ApprovedSpkiSha256 }
    & (Join-Path $PSScriptRoot 'Test-ReleaseChecksums.ps1') @verification | Out-Host
    if (!$LegacyUnsigned) {
        $auditDirectory = $scratch
        if ($SecurityEvidenceDirectory) {
            $auditDirectory = (New-Item -ItemType Directory -Path $SecurityEvidenceDirectory -Force).FullName
        }
        $finalZip = Join-Path $final $zipName
        $finalSetup = Join-Path $final $setupName
        & python $securityTool check $finalZip $finalSetup (Join-Path $auditDirectory 'runtime-security.json')
        if ($LASTEXITCODE -ne 0) { throw 'Final distribution security check failed.' }
        if ($SecurityEvidenceDirectory) {
            & python (Join-Path $PSScriptRoot 'New-DistributionSbom.py') --portable $finalZip --setup $finalSetup `
                --commit $sourceCommit --inno-version 7.1.1 --file-hashes `
                --output (Join-Path $auditDirectory "WinCoreManager-$version-win-x64.cdx.json")
            if ($LASTEXITCODE -ne 0) { throw 'Cannot generate the final distribution SBOM.' }
        }
    }

    # Smoke the extracted ZIP: layout, manifest, recovery verification, SensorHost refusing a normal token, administrative gate closed.
    $smoke = Join-Path $scratch 'smoke'
    [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $final $zipName), $smoke)
    $app = Join-Path $smoke 'WinCoreManager'
    if ($signed) {
        foreach ($image in @('WinCoreManager.exe', 'WinCoreManager.dll', 'WinCoreManager.Update.exe',
            'Recovery/WinCoreManager.Recover.exe', 'WinCore.SensorSetup.exe', 'SensorHost/WinCore.SensorHost.exe')) {
            Confirm-ProductionSignature (Join-Path $app $image)
        }
    }
    Assert-Exit (Join-Path $app 'WinCoreManager.exe') 0 @('--verify-wincore-package', $version)
    $expectedRecoveryExit = 0
    if (!$PublishedBuild) {
        $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
        try {
            $principal = [Security.Principal.WindowsPrincipal]::new($identity)
            if ($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
                # The recoverer refuses elevated tokens. CI can exercise that refusal for a candidate.
                $expectedRecoveryExit = 5
                Write-Host 'Checking that the portable recoverer refuses the elevated candidate-build token.'
            }
        } finally { $identity.Dispose() }
    }
    Assert-Exit (Join-Path $app 'Recovery/WinCoreManager.Recover.exe') $expectedRecoveryExit @('--quiet')
    if ($signPortable) {
        if ($signed) {
        foreach ($image in @('WinCoreManager.exe', 'WinCoreManager.dll', 'WinCoreManager.Update.exe',
            'Recovery/WinCoreManager.Recover.exe', 'WinCore.SensorSetup.exe', 'SensorHost/WinCore.SensorHost.exe')) {
            Confirm-ProductionSignature (Join-Path $app $image)
        }
    }
    # This probe extracts and hashes the complete signed payload, including the bundled runtime.
    Assert-Exit (Join-Path $app 'WinCoreManager.exe') 0 @('--verify-wincore-release', (Join-Path $final $zipName), (Join-Path $final "$zipName.sig")) 300000
    }
    if (!$EnableAdvancedSetup) {
        Assert-Exit (Join-Path $app 'SensorHost/WinCore.SensorHost.exe') 3
        Assert-Exit (Join-Path $app 'SensorHost/WinCore.SensorHost.exe') 20 @('--sensor-service')
        $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
        try {
            $principal = [Security.Principal.WindowsPrincipal]::new($identity)
            if ($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
                foreach ($verb in 'install', 'repair', 'remove') {
                    Assert-Exit (Join-Path $app 'WinCore.SensorSetup.exe') 20 @($verb, 'S-1-5-21-1-2-3-1001')
                }
            } else { Write-Host 'SensorSetup execution probe requires an elevated token. Package hash checks still apply.' }
        } finally { $identity.Dispose() }
    }

    Get-ChildItem -LiteralPath $final -File | Move-Item -Destination $release
    Get-Content -LiteralPath $sums | Out-Host
} catch {
    $buildFailed = $true
    throw
} finally {
    Pop-Location
    $work = Get-Item -LiteralPath $scratch
    if ($work.Parent.FullName -ieq (Resolve-Path -LiteralPath $release).Path -and
        $work.Name -cmatch '^\.build-[a-f0-9]{32}$' -and
        !($work.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        try { Remove-Item -LiteralPath $work.FullName -Recurse -Force }
        catch {
            if (!$buildFailed) { throw }
            Write-Warning "Could not clean failed packaging scratch directory: $($_.Exception.Message)"
        }
    }
}
