<#
.SYNOPSIS
Requires the exact local and remote tag to resolve to the approved commit.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $RepositoryDirectory,
    [Parameter(Mandatory)] [string] $Remote,
    [Parameter(Mandatory)] [ValidatePattern('^v\d+\.\d+\.\d+(?:-rc\.\d+)?$')] [string] $Tag,
    [Parameter(Mandatory)] [ValidatePattern('^[0-9a-f]{40}$')] [string] $Commit
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$ref = "refs/tags/$Tag"
$peeledRef = "$ref^{}"
$localCommit = @(git.exe -C $RepositoryDirectory rev-parse --verify --quiet --end-of-options "$ref^{commit}")
if ($LASTEXITCODE -ne 0 -or $localCommit.Count -ne 1 -or $localCommit[0] -cne $Commit) {
    throw "Local tag $Tag must resolve to $Commit."
}

$rows = @(git.exe -C $RepositoryDirectory ls-remote --exit-code --tags -- $Remote $ref $peeledRef)
if ($LASTEXITCODE -ne 0 -or $rows.Count -notin @(1, 2)) { throw "Could not resolve remote tag $Tag unambiguously." }
$oids = @{}
foreach ($row in $rows) {
    if ($row -cnotmatch '^(?<oid>[0-9a-f]{40})\t(?<ref>\S+)$' -or
        $Matches.ref -cnotin @($ref, $peeledRef) -or $oids.ContainsKey($Matches.ref)) {
        throw "Invalid or ambiguous response for remote tag $Tag."
    }
    $oids.Add($Matches.ref, $Matches.oid)
}
if (!$oids.ContainsKey($ref)) { throw "Missing exact remote tag $Tag." }
$remoteCommit = if ($oids.ContainsKey($peeledRef)) { $oids[$peeledRef] } else { $oids[$ref] }
if ($remoteCommit -cne $Commit) { throw "Remote tag $Tag resolves to $remoteCommit, expected $Commit." }
