[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Payload,
    [Parameter(Mandatory)] [string] $Destination,
    [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+(?:-rc\.\d+)?$')] [string] $Version,
    [string] $Compiler
)

$ErrorActionPreference = 'Stop'
if (!$Compiler) { $Compiler = $env:WINCORE_INNO_COMPILER }
if (!$Compiler) { $Compiler = Join-Path $env:ProgramFiles 'Inno Setup 7/ISCC.exe' }
if (!(Test-Path -LiteralPath $Compiler -PathType Leaf)) {
    throw 'Inno Setup 7.1.1 x64 is required. Set WINCORE_INNO_COMPILER or use Install-PinnedInnoCompiler.ps1.'
}
$Compiler = (Resolve-Path -LiteralPath $Compiler).Path
$compilerDirectory = Split-Path -Parent $Compiler
$pins = @{
    'ISCC.exe'     = 'E0F9F1DC32032650C6629F6DEE41EB6D20BA140E4E3C07C25D8A24F9BA781644'
    'ISCmplr.dll'  = '7BF5943088E20AB95863A640D99C0234CF98E57850AF82CDB465589F994D87DE'
    'Setup.e64'    = 'DB68B336A2FDEBD91850880AB51D7DD3B7A2E9E161BE19E8F568A6802AD43A73'
    'SetupLdr.e64' = '9D58CB13ADD71E36C2057AB49549C5D1AD5005495CAC93D2EB951C5D3004C9DA'
}
if ([IO.Path]::GetFileName($Compiler) -ine 'ISCC.exe') { throw 'Specify the official ISCC.exe.' }
foreach ($file in $pins.Keys) {
    $path = Join-Path $compilerDirectory $file
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -cne $pins[$file]) {
        throw "The compiler component $file differs from the pinned Inno Setup 7.1.1 x64 package."
    }
}
$match = [regex]::Match($Version, '^(\d+)\.(\d+)\.(\d+)(?:-rc\.(\d+))?$')
$part = if ($match.Groups[4].Success) { [uint16] $match.Groups[4].Value } else { 65535 }
if ($match.Groups[4].Success -and $part -eq 65535) { throw 'The installer reserves version field 65535 for Stable.' }
$numbers = @([uint16] $match.Groups[1].Value, [uint16] $match.Groups[2].Value, [uint16] $match.Groups[3].Value, $part)
$orderVersion = ($numbers | ForEach-Object { $_.ToString('D5', [Globalization.CultureInfo]::InvariantCulture) }) -join '.'
$payloadPath = (Resolve-Path -LiteralPath $Payload).Path
$outputPath = (Resolve-Path -LiteralPath $Destination).Path
$script = Join-Path $PSScriptRoot '../installer/WinCoreManager.iss'
& $Compiler '/Qp' "/DAppVersion=$Version" "/DNumericVersion=$($numbers -join '.')" "/DOrderVersion=$orderVersion" "/DSourceDir=$payloadPath" "/DOutputDir=$outputPath" $script | Out-Host
if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed ($LASTEXITCODE)." }
$setup = Join-Path $outputPath "WinCoreManager-$Version-win-x64-setup.exe"
if (!(Test-Path -LiteralPath $setup -PathType Leaf)) { throw 'Inno Setup did not produce the required EXE.' }
$setup
