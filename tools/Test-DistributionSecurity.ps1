[CmdletBinding()]
param([Parameter(Mandatory)] [string] $EvidenceDirectory)

$ErrorActionPreference = 'Stop'
$directory = (New-Item -ItemType Directory -Path $EvidenceDirectory -Force).FullName
$gate = Join-Path $PSScriptRoot 'distribution_runtime.py'
$old = Join-Path $directory 'osv-win-x64-10.0.15.json'
& python $gate probe-runtime 10.0.15 $old
if ($LASTEXITCODE -ne 3) { throw 'The vulnerable runtime was not rejected by a completed advisory check.' }
$ids = @((Get-Content -Raw -LiteralPath $old | ConvertFrom-Json).results.advisories |
    Where-Object blocking | Select-Object -ExpandProperty id)
foreach ($expected in 'GHSA-f3q6-ghr7-mw27','GHSA-g8h8-gjm6-rcx9','GHSA-jhxf-6qff-p2jg',
    'GHSA-mr7c-36pq-2g89','GHSA-v6gj-8rrw-2vg5','GHSA-xgmw-vgg5-rr4v') {
    if ($expected -notin $ids) { throw "OSV did not confirm the expected advisory $expected for 10.0.15." }
}
$patched = Join-Path $directory 'osv-win-x64-10.0.16.json'
& python $gate probe-runtime 10.0.16 $patched
if ($LASTEXITCODE -ne 0) { throw 'The .NET 10.0.16 advisory check did not pass.' }
