[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $PortableZip,
    [Parameter(Mandatory)] [string] $Installer,
    [Parameter(Mandatory)] [string] $Version,
    [string] $Compiler,
    [string] $WorkRoot = [IO.Path]::GetTempPath()
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = (Resolve-Path -LiteralPath $PortableZip).Path
$parent = (Resolve-Path -LiteralPath $WorkRoot).Path
$scratch = Join-Path $parent ('wincore-parity-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $scratch
try {
    $extracted = Join-Path $scratch 'portable'
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $extracted)
    $rebuilt = & (Join-Path $PSScriptRoot 'New-WinCoreInstaller.ps1') -Payload (Join-Path $extracted 'WinCoreManager') `
        -Destination $scratch -Version $Version -Compiler $Compiler
    $expected = (Get-FileHash -LiteralPath $Installer -Algorithm SHA256).Hash
    $actual = (Get-FileHash -LiteralPath $rebuilt -Algorithm SHA256).Hash
    if ($actual -cne $expected) {
        throw "Installer cannot be reproduced from the portable ZIP. Expected SHA-256 $expected, rebuilt $actual."
    }
    Write-Host "Installer matches the portable ZIP (SHA-256 $actual)."
} finally {
    $item = Get-Item -LiteralPath $scratch
    if ($item.Parent.FullName -ieq $parent -and $item.Name -cmatch '^wincore-parity-[0-9a-f]{32}$' -and
        !($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $item.FullName -Recurse -Force
    }
}
