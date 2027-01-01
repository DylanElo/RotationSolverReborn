# Read-only final publication check. No upload/network call and no rebuild.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$EvidenceDirectory,
    [Parameter(Mandatory)][ValidateSet('offline-native-policy-and-replay-model','no-game-data')][string]$ExpectedProfile
)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/ReleaseEvidence.ps1"
$repoRoot=(Resolve-Path "$PSScriptRoot/../..").Path
if ($env:GITHUB_REF_TYPE -cne 'tag' -or $env:GITHUB_REF_NAME -notmatch '^\d+\.\d+\.\d+\.\d+$'){
    throw 'Publication gate requires a numeric version tag'
}
$manifest=Get-Content -LiteralPath (Join-Path $EvidenceDirectory 'release-manifest.json') -Raw|ConvertFrom-Json -AsHashtable
$current=Get-ReleaseSource $repoRoot
if($manifest.schema -ne 1 -or $manifest.source.commit -cne $current.commit -or $manifest.source.tree -cne $current.tree -or
    $manifest.githubRefType -cne 'tag' -or $manifest.githubRefName -cne $env:GITHUB_REF_NAME -or $manifest.profile -cne $ExpectedProfile){
    throw 'Release manifest does not attest the current tag/source/profile'
}
$tested=@($manifest.files | Where-Object {$_.name -ceq $manifest.testedDll})
if($tested.Count -ne 1 -or $tested[0].sha256 -cne $manifest.testedDllSha256){throw 'Manifest tested DLL identity mismatch'}
Assert-ReleaseFileSnapshot $EvidenceDirectory @($manifest.gateReceipt)
$receipt=Get-Content -LiteralPath (Join-Path $EvidenceDirectory 'gate-receipt.json') -Raw|ConvertFrom-Json -AsHashtable
$snapshot=[ordered]@{ source=$manifest.source; profile=$manifest.profile; testedDllSha256=$manifest.testedDllSha256 }
$required=@($manifest.gates|ForEach-Object {$_.name})
Assert-ReleaseGateResult $snapshot $receipt $required
if(($receipt.gates|ConvertTo-Json -Depth 12 -Compress) -cne ($manifest.gates|ConvertTo-Json -Depth 12 -Compress)){
    throw 'Manifest gate inventory differs from verified receipt'
}
foreach($g in $receipt.gates){
    if($g.Contains('log')){Assert-ReleaseFileSnapshot $EvidenceDirectory @($g.log)}
}
if($ExpectedProfile -ceq 'offline-native-policy-and-replay-model'){
    # The scoped observation receipt is part of the exact evidence, not just
    # a log that could be discarded or replaced before publication.
    if(!$manifest.Contains('observationContractReport')){throw 'Missing observation contract report in release manifest'}
    Assert-ReleaseFileSnapshot $EvidenceDirectory @($manifest.observationContractReport)
}
$zip=Assert-ReleaseZip (Join-Path $EvidenceDirectory 'latest.zip') @($manifest.files)
if($zip.sha256 -cne $manifest.package.sha256 -or $zip.bytes -ne $manifest.package.bytes){
    throw 'Staged package changed since validation'
}
Write-Host "Publication gate verified $ExpectedProfile package SHA256 $($zip.sha256)"
