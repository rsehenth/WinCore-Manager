<#
.SYNOPSIS
Opens a portable WinCore Manager copy with opt-in diagnostics for DFC-01 (stack overflow) and DFC-02 (missing file dialog).

.DESCRIPTION
Only the started process receives the variables; nothing is written to the Registry or to global settings.
- stderr.txt receives the runtime's managed stack on a stack overflow and, with WINCORE_DIAGNOSTICS=1, the sanitized
  Trace output of unhandled and handled failures (type, HRESULT, Win32 code, file name, stage, UTC time, assembly,
  site, origin and stack) plus filtered first-chance missing-file and loader errors (capped; repeated probes deduplicated).
- Without this script, every run already appends unhandled errors to a bounded (64 KB) sanitized log:
  <app>\Data\Diagnostics\unhandled-errors.log in portable mode, %LOCALAPPDATA%\WinCoreManager\Diagnostics otherwise.
- WINCORE_DIAGNOSTICS_FILE=<absolute path> (set it yourself before running) also copies the Trace output to that file.
- DFC-02 signature: a FileNotFoundException with file=<none> and origin=pathless-default; stage= and site= name the operation.
- -Dump also asks the bundled createdump.exe for a triage dump on a crash. A dump holds process memory: review it before sharing.
#>
param(
    [Parameter(Mandatory)] [string] $AppDirectory,
    [string] $OutputDirectory = (Join-Path $env:LOCALAPPDATA ('WinCoreManager\Diagnostics\' + (Get-Date -Format 'yyyyMMdd-HHmmss'))),
    [switch] $Dump
)
$ErrorActionPreference = 'Stop'
$exe = Join-Path (Resolve-Path -LiteralPath $AppDirectory) 'WinCoreManager.exe'
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw "WinCoreManager.exe not found in $AppDirectory" }
$null = New-Item -ItemType Directory -Force -Path $OutputDirectory
$stderr = Join-Path $OutputDirectory 'stderr.txt'

$variables = @{ WINCORE_DIAGNOSTICS = '1' }
if ($Dump) {
    $variables.DOTNET_DbgEnableMiniDump = '1'
    $variables.DOTNET_DbgMiniDumpType = '3'
    $variables.DOTNET_DbgMiniDumpName = Join-Path $OutputDirectory 'wincore-%p.dmp'
}
$previous = @{}
foreach ($name in $variables.Keys) {
    $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
    [Environment]::SetEnvironmentVariable($name, $variables[$name], 'Process')
}
try {
    $process = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -RedirectStandardError $stderr -PassThru -Wait
}
finally {
    foreach ($name in $variables.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process') }
}
'Exit code: 0x{0:X8}' -f $process.ExitCode
if ($process.ExitCode -eq -1073741571) { 'Stack overflow (0xC00000FD): the managed stack is in stderr.txt.' }
"Evidence: $OutputDirectory"
