#Requires -Version 5.1
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repository = $PSScriptRoot
$tools = Join-Path $repository 'tools'
$slug = 'rsehenth/WinCore-Manager'
$remote = "https://github.com/$slug.git"
$versionPattern = '^(?<core>(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*))(?:-rc\.(?<rc>0|[1-9][0-9]*))?$'

function Resolve-LocalPath([string] $Value) {
    $value = $Value.Trim()
    if ($value.StartsWith('"') -and $value.EndsWith('"')) {
        $value = $value.Trim('"')
    }
    if ($value -notmatch '^[A-Za-z]:[\\/]' -or $value.Substring(2).Contains(':')) {
        throw 'Informe um caminho local absoluto, como C:\Pasta\arquivo.'
    }
    $path = [IO.Path]::GetFullPath($value).Replace('/', '\')
    # Recuse junctions e links para evitar redirecionamento da custódia ou do staging.
    for ($parent = $path; $parent; $parent = [IO.Path]::GetDirectoryName($parent)) {
        $item = Get-Item -LiteralPath $parent -Force -ErrorAction SilentlyContinue
        if ($null -ne $item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Use caminhos locais sem junctions ou links simbólicos.'
        }
    }
    return $path
}

function Test-PathWithin([string] $Path, [string] $Directory) {
    $root = $Directory.TrimEnd('\') + '\'
    return $Path.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)
}

function Get-ReleaseVersion([string] $Version) {
    if ($Version -cnotmatch $versionPattern) {
        throw 'A versão em Directory.Build.props deve usar X.Y.Z ou X.Y.Z-rc.N.'
    }
    $core = [version] $Matches.core
    $precedence = if ($Matches.ContainsKey('rc')) { [int] $Matches.rc } else { [long]::MaxValue }
    return [pscustomobject] @{ Text = $Version; Core = $core; Precedence = $precedence }
}

function Assert-NewReleaseVersion($Version) {
    # A rc.15 já tem artefatos assinados, mesmo quando não aparece na lista pública.
    $published = @(gh api --hostname github.com --paginate --jq '.[] | select(.draft|not) | .tag_name' "repos/$slug/releases?per_page=100")
    if ($LASTEXITCODE -ne 0) { throw 'Não foi possível consultar as versões publicadas no GitHub oficial.' }
    foreach ($tag in (@('v1.0.0-rc.15') + $published)) {
        if ($tag -cnotmatch '^v') { continue }
        $text = $tag.Substring(1)
        if ($text -cnotmatch $versionPattern) { continue }
        $previous = Get-ReleaseVersion $text
        if ($Version.Core -lt $previous.Core -or
            ($Version.Core -eq $previous.Core -and $Version.Precedence -le $previous.Precedence)) {
            throw "A versão $($Version.Text) precisa ser posterior a $tag. Use um novo commit aprovado."
        }
    }
}

function Get-ReleaseDotnet {
    $required = (Get-Content -LiteralPath (Join-Path $repository 'global.json') -Raw | ConvertFrom-Json).sdk.version
    $command = Get-Command dotnet.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    $candidates = @()
    if ($command) { $candidates += $command.Source }
    $candidates += Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'

    $ErrorActionPreference = 'Continue'
    foreach ($dotnet in ($candidates | Select-Object -Unique)) {
        if (!(Test-Path -LiteralPath $dotnet -PathType Leaf)) { continue }
        $sdk = @(& $dotnet --version 2>$null)
        if ($LASTEXITCODE -eq 0 -and $sdk.Count -eq 1 -and $sdk[0] -ceq $required) {
            return $dotnet
        }
    }
    throw "Instale o SDK .NET $required indicado em global.json."
}

function Assert-BuildDependencies([string] $Dotnet) {
    $runtimes = @(& $Dotnet --list-runtimes --arch x64)
    $runtimeExit = $LASTEXITCODE
    [xml] $props = Get-Content -LiteralPath (Join-Path $repository 'Directory.Build.props') -Raw
    $minimum = [version] $props.Project.PropertyGroup.WinCoreRuntimeVersion
    $compatible = @(foreach ($line in $runtimes) {
        if ($line -match '^Microsoft\.NETCore\.App (\d+\.\d+\.\d+) ') {
            $runtime = [version] $Matches[1]
            if ($runtime.Major -eq $minimum.Major -and $runtime.Minor -eq $minimum.Minor -and $runtime -ge $minimum) { $runtime }
        }
    })
    if ($runtimeExit -ne 0 -or $compatible.Count -eq 0) {
        throw "Instale o runtime .NET $minimum x64 ou um patch mais recente da mesma linha para o SensorHost."
    }
    $vswhere = Join-Path ([Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (!(Test-Path -LiteralPath $vswhere -PathType Leaf)) {
        throw 'Instale as ferramentas de build C++ x64 do Visual Studio com o Windows SDK.'
    }
    $visualStudio = @(& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath)
    if ($LASTEXITCODE -ne 0 -or $visualStudio.Count -ne 1 -or
        !(Test-Path -Path (Join-Path $visualStudio[0] 'VC\Tools\MSVC\*\bin\Hostx64\x64\link.exe') -PathType Leaf)) {
        throw 'Instale as ferramentas C++ x64 do Visual Studio, incluindo link.exe.'
    }
    $kits = Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots' -Name KitsRoot10 -ErrorAction SilentlyContinue
    if ($null -eq $kits -or !(Test-Path -LiteralPath (Join-Path $kits.KitsRoot10 'Lib') -PathType Container)) {
        throw 'Instale um Windows SDK com bibliotecas x64.'
    }
    $nativeLibraries = @(Get-ChildItem -LiteralPath (Join-Path $kits.KitsRoot10 'Lib') -Directory | Where-Object {
        (Test-Path -LiteralPath (Join-Path $_.FullName 'um\x64\kernel32.lib') -PathType Leaf) -and
        (Test-Path -LiteralPath (Join-Path $_.FullName 'ucrt\x64\ucrt.lib') -PathType Leaf)
    })
    if ($nativeLibraries.Count -eq 0) { throw 'O Windows SDK não contém as bibliotecas x64 de UM e UCRT.' }
}

function Assert-StandardSession {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    try {
        $principal = [Security.Principal.WindowsPrincipal]::new($identity)
        if ($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
            throw 'Abra o menu sem elevação para executar o smoke do recuperador.'
        }
    } finally { $identity.Dispose() }
}

function Confirm-PublicKey([string] $Path, [string] $Fingerprint) {
    if ($Fingerprint -cnotmatch '^[0-9A-Fa-f]{64}$') {
        throw 'Informe os 64 dígitos hexadecimais do SHA-256 aprovado na estação de custódia.'
    }
    $base64 = (Get-Content -LiteralPath $Path -Raw).Trim()
    if ($base64 -cnotmatch '^[A-Za-z0-9+/]{122}==$') {
        throw 'A chave pública deve ser um SPKI P-256 em Base64 padrão.'
    }
    $der = [Convert]::FromBase64String($base64)
    # DER de id-ecPublicKey / secp256r1 com ponto de 65 bytes sem compressão.
    $header = '3059301306072A8648CE3D020106082A8648CE3D03010703420004'
    if ([Convert]::ToBase64String($der) -cne $base64 -or
        !([BitConverter]::ToString($der).Replace('-', '').StartsWith($header, [StringComparison]::Ordinal))) {
        throw 'A chave pública deve ser um SPKI P-256 canônico.'
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $actual = [BitConverter]::ToString($sha.ComputeHash($der)).Replace('-', '') }
    finally { $sha.Dispose() }
    if ($actual -ine $Fingerprint) { throw 'A impressão digital da chave pública diverge do valor aprovado.' }
}

function Assert-SignerAvailable([string] $Signer, [string] $PublicKey) {
    if ([IO.Path]::GetExtension($Signer) -ine '.exe' -or !(Test-Path -LiteralPath $Signer -PathType Leaf)) {
        throw 'Informe o executável P-256 provisionado na estação de custódia.'
    }
    # O assinador de referência importa o SPKI e retorna 2 ao recusar esta prova pública de tamanho inválido.
    $ErrorActionPreference = 'Continue'
    $global:LASTEXITCODE = -1
    & $Signer verify $PublicKey $PublicKey $PublicKey 2>$null | Out-Null
    if ($LASTEXITCODE -ne 2) { throw 'O assinador P-256 não respondeu como esperado ao teste de verificação pública.' }
}

function New-ReleaseDirectory([string] $Destination) {
    $parent = Split-Path -Parent $Destination
    $null = [IO.Directory]::CreateDirectory($parent)
    $reservation = Join-Path $parent ('.wincore-staging-' + [guid]::NewGuid().ToString('N'))
    $null = [IO.Directory]::CreateDirectory($reservation)
    try {
        # O rename no mesmo volume falha se o destino já existir, inclusive em execuções simultâneas.
        [IO.Directory]::Move($reservation, $Destination)
    } catch {
        [IO.Directory]::Delete($reservation)
        throw "Não foi possível reservar uma pasta nova para a release. $($_.Exception.Message)"
    }
}

function Invoke-PortableBuild($Release, [string] $Signer) {
    $pathBeforeBuild = $env:PATH
    $secretPath = Read-Host 'Caminho absoluto da chave privada PKCS#8 criptografada (entrada oculta)' -AsSecureString
    try {
        if ($null -eq $secretPath -or $secretPath.Length -eq 0) { throw 'Assinatura cancelada.' }
        $buffer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secretPath)
        try {
            $keyPath = Resolve-LocalPath ([Runtime.InteropServices.Marshal]::PtrToStringBSTR($buffer))
            if (!(Test-Path -LiteralPath $keyPath -PathType Leaf) -or
                (Test-PathWithin $keyPath $repository) -or (Test-PathWithin $keyPath $Release.Directory) -or
                $keyPath -ieq $Release.PublicKey -or $keyPath -ieq $Signer) {
                throw 'Caminho inválido para a custódia.'
            }
        } catch {
            throw 'A chave privada deve existir como arquivo local de custódia, fora do checkout e do staging.'
        } finally {
            [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($buffer)
        }

        New-ReleaseDirectory $Release.Directory
        try {
            $env:WINCORE_P256_PRIVATE_KEY_FILE = $keyPath
            $parameters = @{
                ReleaseDirectory = $Release.Directory; PublishedBuild = $true; Commit = $Release.Commit
                PortablePublicKeyFile = $Release.PublicKey; PortableSigner = $Signer
                ApprovedSpkiSha256 = $Release.Fingerprint; Dotnet = $Release.Dotnet
            }
            & (Join-Path $tools 'New-PortableRelease.ps1') @parameters | Out-Host
        } catch {
            # Omita o caminho de custódia dos diagnósticos de exceção.
            $detail = [regex]::Replace($_.Exception.Message, [regex]::Escape($keyPath), '[caminho protegido]', 'IgnoreCase')
            throw "Empacotamento interrompido. $detail"
        }
    } finally {
        Remove-Item Env:WINCORE_P256_PRIVATE_KEY_FILE -ErrorAction SilentlyContinue
        $env:PATH = $pathBeforeBuild
        if ($null -ne $secretPath) { $secretPath.Dispose() }
    }
}

function Open-ReleaseAssets($Release, [Collections.Generic.List[IO.FileStream]] $Locks) {
    foreach ($asset in $Release.Assets.Values) {
        $item = Get-Item -LiteralPath $asset -Force
        if ($item -isnot [IO.FileInfo] -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Artefato inválido: $($item.Name)."
        }
        $Locks.Add([IO.File]::OpenRead($asset))
    }
}

function Invoke-ReleaseSmoke([string] $Image, [string[]] $Arguments) {
    $quoted = @($Arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $process = Start-Process -FilePath $Image -WorkingDirectory (Split-Path -Parent $Image) -ArgumentList $quoted -WindowStyle Hidden -PassThru
    try {
        $null = $process.Handle
        if (!$process.WaitForExit(30000)) {
            $process.Kill()
            throw "Tempo limite no smoke de $(Split-Path -Leaf $Image)."
        }
        if ($process.ExitCode -ne 0) {
            throw "Smoke de $(Split-Path -Leaf $Image) falhou, código $($process.ExitCode)."
        }
    } finally { $process.Dispose() }
}

function Confirm-ReleaseArtifacts($Release) {
    $locks = [Collections.Generic.List[IO.FileStream]]::new()
    try {
        $checkedDirectory = Resolve-LocalPath $Release.Directory
        Open-ReleaseAssets $Release $locks
        $parameters = @{
            ReleaseDirectory = $checkedDirectory; Mode = 'SignedPublished'; Version = $Release.Version
            ExpectedCommit = $Release.Commit; PortablePublicKeyFile = $Release.PublicKey
            ApprovedSpkiSha256 = $Release.Fingerprint; Dotnet = $Release.Dotnet; RequireDual = $true
        }
        $commit = & (Join-Path $tools 'Test-ReleaseChecksums.ps1') @parameters
        if ($commit -cne $Release.Commit) { throw 'O verificador não confirmou o SHA aprovado.' }

        $temp = Resolve-LocalPath ([IO.Path]::GetTempPath())
        $inspection = Join-Path $temp ('wincore-inspection-' + [guid]::NewGuid().ToString('N'))
        $null = New-Item -ItemType Directory -Path $inspection
        try {
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            [IO.Compression.ZipFile]::ExtractToDirectory($Release.Assets.Portable, $inspection)
            $portable = Join-Path $inspection 'WinCoreManager'
            $app = Join-Path $portable 'WinCoreManager.exe'
            Invoke-ReleaseSmoke $app @('--verify-wincore-package', $Release.Version)
            Invoke-ReleaseSmoke $app @('--verify-wincore-release', $Release.Assets.Portable, $Release.Assets.Signature)
            Invoke-ReleaseSmoke (Join-Path $portable 'Recovery\WinCoreManager.Recover.exe') @('--quiet')
            $safeInspection = Resolve-LocalPath $inspection
            if ([IO.Path]::GetDirectoryName($safeInspection) -ine $temp.TrimEnd('\')) {
                throw 'A pasta de inspeção mudou durante a verificação.'
            }
            Remove-Item -LiteralPath $safeInspection -Recurse -Force
        } catch {
            throw "$($_.Exception.Message) Pasta de inspeção: $inspection."
        }
        foreach ($name in $Release.Assets.Keys) {
            $Release.Hashes[$name] = (Get-FileHash -LiteralPath $Release.Assets[$name] -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    } finally {
        foreach ($lock in $locks) { $lock.Dispose() }
    }
}

function Resolve-CheckoutPreflight {
    $script = Join-Path $tools 'Assert-ReleaseCheckout.ps1'
    $checkout = & $script -RepositoryDirectory $repository -Remote $remote
    if ($checkout.Status -ceq 'Current') {
        Write-Host "Checkout: main $($checkout.Head), atualizado em relação ao main oficial."
        return $checkout
    }
    if ($checkout.Status -cne 'Stale') { throw 'O checkout não está no estado esperado para preparar a release.' }
    Write-Host 'Checkout: desatualizado em relação ao main oficial.'
    Write-Host "Commit atual: $($checkout.Head)"
    Write-Host "Commit oficial: $($checkout.RemoteCommit)"
    if ((Read-Host 'Digite ATUALIZAR para buscar o main oficial e aplicar fast-forward') -cne 'ATUALIZAR') {
        throw 'Atualização não autorizada. Atualize o checkout dedicado para o commit oficial e execute novamente. Nenhum artefato foi preparado.'
    }
    $updated = & $script -RepositoryDirectory $repository -Remote $remote -FastForward
    Write-Host "Checkout atualizado: $($updated.PreviousHead) -> $($updated.Head)."
    if ($updated.RestartRequired) {
        $script:RestartRequired = $true
        throw 'Os scripts do Release Automation mudaram nesta atualização. Feche esta janela e abra Release-WinCore.cmd novamente. Nenhum artefato foi preparado.'
    }
    return $updated
}

function Prepare-Release {
    Assert-StandardSession
    Write-Host 'Etapa: validação do checkout oficial.'
    $checkout = Resolve-CheckoutPreflight
    $commit = & (Join-Path $tools 'Assert-ReleaseGate.ps1')
    if ($commit -cnotmatch '^[0-9a-f]{40}$') { throw 'O gate não retornou um SHA aprovado.' }
    Write-Host "CI: aprovado para o commit $commit."
    [xml] $props = Get-Content -LiteralPath (Join-Path $repository 'Directory.Build.props') -Raw
    $version = Get-ReleaseVersion $props.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
    $dotnet = Get-ReleaseDotnet
    Write-Host "Versão $($version.Text) | Tag v$($version.Text) | SHA $commit"

    $default = Join-Path $repository "artifacts\release-$($version.Text)"
    $choice = Read-Host "Pasta de saída ou de retomada [Enter para $default]"
    $directory = if ($choice) { Resolve-LocalPath $choice } else { Resolve-LocalPath $default }
    $existing = Test-Path -LiteralPath $directory
    if ($existing) {
        if (!(Test-Path -LiteralPath $directory -PathType Container) -or
            (Read-Host 'A pasta existe. Digite VALIDAR para verificar os artefatos existentes') -cne 'VALIDAR') {
            throw 'Operação cancelada. Escolha outra pasta para um novo empacotamento.'
        }
    } else {
        if (Test-PathWithin $directory $repository) {
            git.exe check-ignore --quiet -- $directory
            if ($LASTEXITCODE -ne 0) { throw 'Use uma pasta fora do checkout ou uma pasta de staging ignorada pelo Git.' }
        }
        Assert-NewReleaseVersion $version
        Write-Host "Notas: lendo docs/releases/v$($version.Text).md no commit $commit."
        $null = & (Join-Path $tools 'Get-ReleaseNotes.ps1') -RepositoryDirectory $repository -Version $version.Text -Commit $commit
        Write-Host "Notas: válidas no commit $commit."
        Assert-BuildDependencies $dotnet
    }
    $publicKey = Resolve-LocalPath (Read-Host 'Caminho do arquivo SPKI público aprovado')
    $fingerprint = (Read-Host 'SHA-256 do SPKI confirmado no registro de custódia').Trim()
    $keyLock = [IO.File]::OpenRead($publicKey)
    try {
        Confirm-PublicKey $publicKey $fingerprint
        $baseName = "WinCoreManager-$($version.Text)"
        $zip = Join-Path $directory "$baseName-win-x64-portable.zip"
        $setup = Join-Path $directory "$baseName-win-x64-setup.exe"
        $distribution = Join-Path $directory "$baseName-win-x64-distribution.txt"
        $release = [pscustomobject] @{
            Version = $version.Text; Commit = $commit; Directory = $directory; Dotnet = $dotnet
            PublicKey = $publicKey; Fingerprint = $fingerprint
            Assets = [ordered] @{
                Portable = $zip; Source = Join-Path $directory "$baseName-source.zip"
                Signature = "$zip.sig"; Checksums = Join-Path $directory 'SHA256SUMS.txt'
                Installer = $setup; InstallerSignature = "$setup.sig"
                Distribution = $distribution; DistributionSignature = "$distribution.sig"
            }
            Hashes = @{}
        }
        try {
            if (!$existing) {
                $signer = Resolve-LocalPath (Read-Host 'Caminho do executável P-256 provisionado')
                Assert-SignerAvailable $signer $publicKey
                $null = & (Join-Path $tools 'Assert-ReleaseGate.ps1') -Commit $commit
                Invoke-PortableBuild $release $signer
            }
            Confirm-ReleaseArtifacts $release
        } catch {
            Write-Host "Pasta de trabalho da release: $directory"
            Write-Host 'Retome pela opção 1 com VALIDAR se todos os artefatos estiverem completos.'
            Write-Host 'Para reconstruir, escolha uma pasta nova e preserve a anterior.'
            throw
        }
    } finally { $keyLock.Dispose() }

    Write-Host "Release $($release.Version) validada. SHA $($release.Commit)"
    Write-Host "Pasta $($release.Directory)"
    foreach ($name in $release.Assets.Keys) {
        Write-Host "$($release.Hashes[$name])  $(Split-Path -Leaf $release.Assets[$name])"
    }
    return $release
}

function Publish-VerifiedRelease($Release) {
    $tag = "v$($Release.Version)"
    $null = & (Join-Path $tools 'Assert-ReleaseGate.ps1') -Commit $Release.Commit
    $notes = & (Join-Path $tools 'Get-ReleaseNotes.ps1') -RepositoryDirectory $repository -Version $Release.Version -Commit $Release.Commit
    Assert-NewReleaseVersion (Get-ReleaseVersion $Release.Version)
    & (Join-Path $tools 'Assert-ReleaseTag.ps1') -RepositoryDirectory $repository -Remote $remote -Tag $tag -Commit $Release.Commit

    $locks = [Collections.Generic.List[IO.FileStream]]::new()
    $pathBeforePublish = $env:PATH
    $keyLock = $null
    $notesFile = $null
    $notesLock = $null
    try {
        try {
            $null = Resolve-LocalPath $Release.Directory
            Open-ReleaseAssets $Release $locks
            foreach ($name in $Release.Assets.Keys) {
                $currentHash = (Get-FileHash -LiteralPath $Release.Assets[$name] -Algorithm SHA256).Hash
                if ($currentHash -ine $Release.Hashes[$name]) { throw 'Um artefato mudou após a validação.' }
            }
        } catch {
            $Release.Hashes.Clear()
            throw 'Os artefatos validados já não estão disponíveis ou mudaram. Retome pela opção 1.'
        }
        $keyLock = [IO.File]::OpenRead((Resolve-LocalPath $Release.PublicKey))
        $notesFile = [IO.Path]::GetTempFileName()
        [IO.File]::WriteAllText($notesFile, $notes, [Text.UTF8Encoding]::new($false))
        $notesLock = [IO.File]::OpenRead($notesFile)
        $env:PATH = (Split-Path -Parent $Release.Dotnet) + ';' + $pathBeforePublish
        $parameters = @{
            ReleaseDirectory = $Release.Directory; Commit = $Release.Commit
            PortablePublicKeyFile = $Release.PublicKey; ApprovedSpkiSha256 = $Release.Fingerprint
            NotesFile = $notesFile
        }
        try { & (Join-Path $tools 'Publish-GitHubRelease.ps1') @parameters | Out-Host }
        catch {
            Write-Host 'Se ficou um rascunho no GitHub, mantenha-o privado e consulte docs/RELEASE-MENU.md.'
            throw
        }
    } finally {
        $env:PATH = $pathBeforePublish
        if ($null -ne $notesLock) { $notesLock.Dispose() }
        if ($notesFile) { Remove-Item -LiteralPath $notesFile -ErrorAction SilentlyContinue }
        if ($null -ne $keyLock) { $keyLock.Dispose() }
        foreach ($lock in $locks) { $lock.Dispose() }
    }
}

function Invoke-ReleaseMenu {
    $release = $null
    $script:RestartRequired = $false
    while ($true) {
        Write-Host ''
        Write-Host 'WinCore Manager | Release oficial'
        Write-Host '1 - Preparar release'
        $canPublish = $null -ne $release -and $release.Hashes.Count -eq $release.Assets.Count
        if ($canPublish) { Write-Host '2 - Publicar release' }
        else { Write-Host '2 - Publicar release (requer validação)' }
        Write-Host '3 - Sair'
        $choice = Read-Host 'Operação'
        if ($null -eq $choice) { return }
        try {
            switch ($choice.Trim()) {
                '1' {
                    $release = $null
                    $release = Prepare-Release
                }
                '2' {
                    if (!$canPublish) { throw 'Valide os artefatos pela opção 1 antes de publicar.' }
                    Publish-VerifiedRelease $release
                    Write-Host "Release v$($release.Version) publicada no GitHub."
                    $release = $null
                }
                '3' { return }
                default { Write-Host 'Escolha 1, 2 ou 3.' }
            }
        } catch {
            Write-Host "Operação interrompida. $($_.Exception.Message)" -ForegroundColor Red
            if ($script:RestartRequired) { return }
        }
    }
}

Push-Location -LiteralPath $repository
$initialKeyPath = $env:WINCORE_P256_PRIVATE_KEY_FILE
try {
    Remove-Item Env:WINCORE_P256_PRIVATE_KEY_FILE -ErrorAction SilentlyContinue
    Invoke-ReleaseMenu
} finally {
    [Environment]::SetEnvironmentVariable('WINCORE_P256_PRIVATE_KEY_FILE', $initialKeyPath, 'Process')
    Pop-Location
}
