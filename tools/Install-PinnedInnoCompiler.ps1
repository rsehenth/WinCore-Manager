# Provisions the verified compiler in portable mode.
[CmdletBinding()]
param([Parameter(Mandatory)] [string] $ToolDirectory)

$ErrorActionPreference = 'Stop'
$root = (New-Item -ItemType Directory -Force -Path $ToolDirectory).FullName
$bootstrap = Join-Path $root 'innosetup-7.1.1-x64.exe'
$compiler = Join-Path $root 'compiler'
$download = 'https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe'
if (!(Test-Path -LiteralPath $bootstrap)) {
    try { Invoke-WebRequest -UseBasicParsing -Uri $download -OutFile $bootstrap }
    catch {
        $release = Invoke-RestMethod 'https://api.github.com/repos/jrsoftware/issrc/releases/tags/is-7_1_1'
        $asset = $release.assets | Where-Object { $_.browser_download_url -ceq $download }
        if (!$asset) { throw 'Pinned compiler not found in the official release.' }
        Invoke-WebRequest -UseBasicParsing -Uri ($asset.url + '?download=1') -Headers @{ Accept = 'application/octet-stream' } -OutFile $bootstrap
    }
}
if ((Get-FileHash -LiteralPath $bootstrap -Algorithm SHA256).Hash -ine '8a5a6711c3766a6e5fb74f280ba0e3551e719ce94538d901fdbd1f8f9920b3f0') {
    throw 'The Inno Setup 7.1.1 x64 download differs from its pinned SHA-256.'
}
$arguments = '/PORTABLE=1 /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOICONS /DIR="{0}"' -f $compiler
$process = Start-Process -FilePath $bootstrap -ArgumentList $arguments -Wait -PassThru -WindowStyle Hidden
try {
    if ($process.ExitCode -ne 0) { throw "Inno Setup compiler provisioning failed ($($process.ExitCode))." }
} finally { $process.Dispose() }
Join-Path $compiler 'ISCC.exe'
